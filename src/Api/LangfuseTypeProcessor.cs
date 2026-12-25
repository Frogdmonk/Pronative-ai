using System.Diagnostics;
using OpenTelemetry;

namespace Api;

// Runs for every span just before it is exported. Our code marks spans with the OpenInference
// kind (AGENT, TOOL, RETRIEVER, EMBEDDING); Langfuse wants langfuse.observation.type instead.
// Doing the translation here keeps it in one place, so the agents and tools stay unchanged.
// It must be added BEFORE the exporters in Program.cs, because processors run in order.
public sealed class LangfuseTypeProcessor : BaseProcessor<Activity>
{
    // Microsoft.Extensions.AI's span around the whole "model -> tool -> model" loop.
    public const string ToolLoopSpanName = "orchestrate_tools";
    private const string UsagePrefix = "gen_ai.usage.";

    public override void OnEnd(Activity data)
    {
        if (data.DisplayName == ToolLoopSpanName)
        {
            MarkToolLoop(data);
            return;
        }

        if (data.GetTagItem(Telemetry.LangfuseType) is not null) return; // set explicitly: keep it

        var type = Telemetry.LangfuseTypeFor(data.GetTagItem(Telemetry.SpanKind) as string);
        if (type is not null) data.SetTag(Telemetry.LangfuseType, type);
    }

    // The loop span repeats the token totals of the model calls inside it. Langfuse would add them
    // up twice, so keep the totals as metadata (still visible) and remove them as usage.
    private static void MarkToolLoop(Activity data)
    {
        data.SetTag(Telemetry.LangfuseType, "chain");

        var usageTags = data.TagObjects.Where(t => t.Key.StartsWith(UsagePrefix, StringComparison.Ordinal)).ToList();
        foreach (var (key, value) in usageTags)
        {
            data.SetTag(Telemetry.LangfuseMetadataPrefix + "total_" + key[UsagePrefix.Length..].Replace('.', '_'), value);
            data.SetTag(key, null); // null removes the tag
        }
    }
}
