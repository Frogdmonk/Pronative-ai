using System.Diagnostics;
using System.Text.Json;
using System.Text.Json.Nodes;
using OpenTelemetry;

namespace Api;

// Runs for every span just before it is exported. Our code marks spans with the OpenInference
// kind (AGENT, TOOL, RETRIEVER, EMBEDDING); Langfuse wants langfuse.observation.type instead.
// It also fills in input/output where Langfuse would otherwise show "undefined".
// Doing the translation here keeps it in one place, so the agents and tools stay unchanged.
// It must be added BEFORE the exporters in Program.cs, because processors run in order.
public sealed class LangfuseTypeProcessor : BaseProcessor<Activity>
{
    // Microsoft.Extensions.AI's span around the whole "model -> tool -> model" loop.
    public const string ToolLoopSpanName = "orchestrate_tools";
    private const string UsagePrefix = "gen_ai.usage.";
    // What the model sent back. Only recorded when TRACE_SENSITIVE_DATA=true.
    private const string OutputMessages = "gen_ai.output.messages";

    public override void OnEnd(Activity data)
    {
        if (data.DisplayName == ToolLoopSpanName)
        {
            MarkToolLoop(data);
            return;
        }

        if (data.GetTagItem(OutputMessages) is string messages) DescribeModelOutput(data, messages);
        if (data.GetTagItem(Telemetry.SpanKind) as string == "AGENT") CopyToHttpRequest(data);

        if (data.GetTagItem(Telemetry.LangfuseType) is not null) return; // set explicitly: keep it

        var type = Telemetry.LangfuseTypeFor(data.GetTagItem(Telemetry.SpanKind) as string);
        if (type is not null) data.SetTag(Telemetry.LangfuseType, type);
    }

    // The loop span repeats the token totals of the model calls inside it. Langfuse would add them
    // up twice, so keep the totals as metadata (still visible) and remove them as usage.
    // The framework gives this span no input or output, so borrow the customer's question from the
    // parent agent span. The output was already set by the last model call that replied with text.
    private static void MarkToolLoop(Activity data)
    {
        data.SetTag(Telemetry.LangfuseType, "chain");

        var usageTags = data.TagObjects.Where(t => t.Key.StartsWith(UsagePrefix, StringComparison.Ordinal)).ToList();
        foreach (var (key, value) in usageTags)
        {
            data.SetTag(Telemetry.LangfuseMetadataPrefix + "total_" + key[UsagePrefix.Length..].Replace('.', '_'), value);
            data.SetTag(key, null); // null removes the tag
        }

        if (data.Parent?.GetTagItem(Telemetry.InputValue) is string question)
            data.SetTag(Telemetry.LangfuseInput, question);
    }

    // A model call either answers in text or asks for tools. Langfuse shows only text parts, so a
    // "please call SearchPolicy" reply appears as undefined. Give it a readable tool-call list.
    // A text reply is also copied onto the enclosing tool loop (still running) as its output.
    private static void DescribeModelOutput(Activity data, string messages)
    {
        var parts = ReadParts(messages);
        if (parts.Count == 0) return;

        var text = string.Concat(parts.Where(p => Type(p) == "text").Select(p => (string?)p["content"]));
        if (text.Length > 0)
        {
            if (data.Parent?.DisplayName == ToolLoopSpanName) data.Parent.SetTag(Telemetry.LangfuseOutput, text);
            return;
        }

        var calls = parts.Where(p => Type(p) == "tool_call")
            .Select(p => new JsonObject { ["name"] = p["name"]?.DeepClone(), ["arguments"] = p["arguments"]?.DeepClone() })
            .ToArray<JsonNode?>();
        if (calls.Length > 0)
            data.SetTag(Telemetry.LangfuseOutput, new JsonObject { ["tool_calls"] = new JsonArray(calls) }.ToJsonString());
    }

    // ASP.NET Core's "POST /chat" span never records request or response bodies, and Langfuse takes
    // a trace's input/output from its top span. Copy the question and reply up from the agent span
    // (the request span is still running when the agent span ends), so the trace list shows them.
    private static void CopyToHttpRequest(Activity agent)
    {
        if (agent.Parent is not { Kind: ActivityKind.Server } request) return;

        if (agent.GetTagItem(Telemetry.InputValue) is string question) request.SetTag(Telemetry.LangfuseInput, question);
        if (agent.GetTagItem(Telemetry.OutputValue) is string reply) request.SetTag(Telemetry.LangfuseOutput, reply);
    }

    // gen_ai.output.messages is [{ "role": ..., "parts": [ { "type": ... }, ... ] }, ...].
    private static List<JsonNode> ReadParts(string messages)
    {
        try
        {
            return JsonNode.Parse(messages) is JsonArray list
                ? list.SelectMany(m => m?["parts"] as JsonArray ?? []).OfType<JsonNode>().ToList()
                : [];
        }
        catch (JsonException)
        {
            return []; // not the shape we expect: leave the span as it is
        }
    }

    private static string? Type(JsonNode part) =>
        part["type"]?.GetValueKind() == JsonValueKind.String ? (string?)part["type"] : null;
}
