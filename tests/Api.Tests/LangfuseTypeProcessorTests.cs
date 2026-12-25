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

    private const string OutputMessages = "gen_ai.output.messages";

    [Fact]
    public void OnEnd_GivesAModelCallThatOnlyAskedForAToolAReadableOutput()
    {
        var span = EndSpan("chat gpt-4.1-mini", (OutputMessages,
            """[{"role":"assistant","parts":[{"type":"tool_call","id":"call_1","name":"SearchPolicy","arguments":{"question":"warranty"}}]}]"""));

        Assert.Equal("""{"tool_calls":[{"name":"SearchPolicy","arguments":{"question":"warranty"}}]}""",
            span.GetTagItem(Telemetry.LangfuseOutput));
    }

    [Fact]
    public void OnEnd_LeavesAModelCallWithATextReplyToLangfusesOwnMapping()
    {
        var span = EndSpan("chat gpt-4.1-mini", (OutputMessages,
            """[{"role":"assistant","parts":[{"type":"text","content":"Covered for 12 months."}]}]"""));

        Assert.Null(span.GetTagItem(Telemetry.LangfuseOutput));
    }

    [Theory]
    [InlineData("not json")]
    [InlineData("""{"role":"assistant"}""")]
    public void OnEnd_IgnoresOutputMessagesItCannotRead(string messages)
    {
        var span = EndSpan("chat gpt-4.1-mini", (OutputMessages, messages));

        Assert.Null(span.GetTagItem(Telemetry.LangfuseOutput));
    }

    [Fact]
    public void OnEnd_GivesTheToolLoopTheQuestionAsInputAndTheFinalReplyAsOutput()
    {
        using var agent = source.StartActivity("agent.reply")!;
        agent.SetTag(Telemetry.InputValue, "Is my speaker covered?");
        var loop = source.StartActivity(LangfuseTypeProcessor.ToolLoopSpanName)!;
        EndSpan("chat gpt-4.1-mini", (OutputMessages,
            """[{"role":"assistant","parts":[{"type":"tool_call","id":"c","name":"SearchPolicy","arguments":{}}]}]"""));
        EndSpan("chat gpt-4.1-mini", (OutputMessages,
            """[{"role":"assistant","parts":[{"type":"text","content":"Covered for 12 months."}]}]"""));
        loop.Stop();
        processor.OnEnd(loop);

        Assert.Equal("Is my speaker covered?", loop.GetTagItem(Telemetry.LangfuseInput));
        Assert.Equal("Covered for 12 months.", loop.GetTagItem(Telemetry.LangfuseOutput));
    }

    [Fact]
    public void OnEnd_CopiesTheAgentsQuestionAndReplyOntoTheHttpRequestSpan()
    {
        using var request = source.StartActivity("POST /chat", ActivityKind.Server)!;

        EndSpan("agent.reply", (Telemetry.SpanKind, "AGENT"),
            (Telemetry.InputValue, "Where is ORD-1001?"), (Telemetry.OutputValue, "It has shipped."));

        Assert.Equal("Where is ORD-1001?", request.GetTagItem(Telemetry.LangfuseInput));
        Assert.Equal("It has shipped.", request.GetTagItem(Telemetry.LangfuseOutput));
    }

    [Fact]
    public void OnEnd_DoesNotCopyTheAgentsTextOntoAParentThatIsNotAnHttpRequest()
    {
        using var parent = source.StartActivity("some.step")!;

        EndSpan("agent.reply", (Telemetry.SpanKind, "AGENT"), (Telemetry.InputValue, "Hi"));

        Assert.Null(parent.GetTagItem(Telemetry.LangfuseInput));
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
