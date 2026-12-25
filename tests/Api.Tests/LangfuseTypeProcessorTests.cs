using System.Diagnostics;
using Api.Services;

namespace Api.Tests;

public sealed class LangfuseTypeProcessorTests : IDisposable
{
    private readonly ActivitySource source = new("Tests.Langfuse");
    private readonly ActivityListener listener;
    private readonly LangfuseTypeProcessor processor = new();

    public LangfuseTypeProcessorTests()
    {
        // Without a listener, StartActivity returns null. This one records everything from our test source.
        listener = new ActivityListener
        {
            ShouldListenTo = s => s.Name == "Tests.Langfuse",
            Sample = (ref ActivityCreationOptions<ActivityContext> _) => ActivitySamplingResult.AllDataAndRecorded,
        };
        ActivitySource.AddActivityListener(listener);
    }

    public void Dispose()
    {
        listener.Dispose();
        source.Dispose();
    }

    private Activity EndSpan(string name, params (string Key, object? Value)[] tags)
    {
        var span = source.StartActivity(name)!;
        foreach (var (key, value) in tags) span.SetTag(key, value);
        span.Stop();
        processor.OnEnd(span);
        return span;
    }

    [Theory]
    [InlineData("AGENT", "agent")]
    [InlineData("TOOL", "tool")]
    [InlineData("RETRIEVER", "retriever")]
    [InlineData("EMBEDDING", "embedding")]
    [InlineData("LLM", "generation")]
    public void OnEnd_CopiesTheOpenInferenceKindToTheLangfuseType(string kind, string expected)
    {
        var span = EndSpan("step", (Telemetry.SpanKind, kind));

        Assert.Equal(expected, span.GetTagItem(Telemetry.LangfuseType));
    }

    [Fact]
    public void OnEnd_KeepsATypeThatWasSetExplicitly()
    {
        var span = EndSpan("step", (Telemetry.SpanKind, "TOOL"), (Telemetry.LangfuseType, "guardrail"));

        Assert.Equal("guardrail", span.GetTagItem(Telemetry.LangfuseType));
    }

    [Fact]
    public void OnEnd_LeavesSpansWithoutAKindAlone()
    {
        var span = EndSpan("rag.search_index");

        Assert.Null(span.GetTagItem(Telemetry.LangfuseType));
    }

    [Fact]
    public void OnEnd_MovesToolLoopTokenTotalsToMetadata_SoLangfuseDoesNotCountThemTwice()
    {
        var span = EndSpan(LangfuseTypeProcessor.ToolLoopSpanName,
            ("gen_ai.usage.input_tokens", 1790), ("gen_ai.usage.output_tokens", 68));

        Assert.Equal("chain", span.GetTagItem(Telemetry.LangfuseType));
        Assert.Null(span.GetTagItem("gen_ai.usage.input_tokens"));
        Assert.Null(span.GetTagItem("gen_ai.usage.output_tokens"));
        Assert.Equal(1790, span.GetTagItem(Telemetry.LangfuseMetadataPrefix + "total_input_tokens"));
        Assert.Equal(68, span.GetTagItem(Telemetry.LangfuseMetadataPrefix + "total_output_tokens"));
    }

    [Theory]
    [InlineData(null)]
    [InlineData("SOMETHING_ELSE")]
    public void LangfuseTypeFor_ReturnsNullForUnknownKinds(string? kind)
    {
        Assert.Null(Telemetry.LangfuseTypeFor(kind));
    }

    [Fact]
    public void DescribeHits_ListsEachHitWithItsScore_BestFirst()
    {
        var hits = new[] { new PolicyHit("Warranty", "12 months.", 0.033), new PolicyHit("Returns", "30 days.", 0.032) };

        var json = AzureSearchPolicy.DescribeHits(hits);

        Assert.Equal(
            """[{"title":"Warranty","score":0.033,"text":"12 months."},{"title":"Returns","score":0.032,"text":"30 days."}]""",
            json);
    }
}
