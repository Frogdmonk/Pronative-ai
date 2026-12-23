using System.Diagnostics;

namespace Api;

// One ActivitySource for the whole app. Every span we create comes from here.
// The name is how Program.cs tells OpenTelemetry "listen to this source".
public static class Telemetry
{
    public const string SourceName = "SupportAgent";

    public static readonly ActivitySource Source = new(SourceName);

    // OpenInference attribute names, so AI trace tools (Langfuse) can read the spans.
    public const string SpanKind = "openinference.span.kind";
    public const string ToolName = "tool.name";
    public const string InputValue = "input.value";
    public const string OutputValue = "output.value";

    // Runs one tool inside a TOOL span and logs it. Both agents call tools through here,
    // so the trace looks the same whether a rule or a model chose the tool.
    public static string RunTool(ILogger logger, string toolName, string input, Func<string, string> tool)
    {
        using var span = Source.StartActivity($"tool.{toolName}");
        span?.SetTag(SpanKind, "TOOL");
        span?.SetTag(ToolName, toolName);
        span?.SetTag(InputValue, input);

        string result;
        try
        {
            result = tool(input);
        }
        catch (Exception ex)
        {
            // The full detail goes to the log and the trace; the model and customer get a safe message.
            logger.LogError(ex, "Tool {Tool} failed for input {Input}", toolName, input);
            span?.SetStatus(ActivityStatusCode.Error, ex.GetType().Name);
            result = $"The {toolName} tool is unavailable right now. Tell the customer you could not " +
                     "complete that step, and offer to create a support ticket.";
        }

        span?.SetTag(OutputValue, result);
        logger.LogInformation("TOOL CALL {Tool}({Input}) -> {Result}", toolName, input, result);
        return result;
    }
}
