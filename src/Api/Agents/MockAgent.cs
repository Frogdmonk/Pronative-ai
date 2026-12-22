using System.Collections.Concurrent;
using System.Text.RegularExpressions;
using Api.Services;

namespace Api.Agents;

// A rule-based stand-in for the real model. It does what the real agent will do:
//   1. decide which tool is needed,
//   2. call it (SupportTools runs it),
//   3. turn the tool result into a reply.
public partial class MockAgent(SupportTools tools, ILogger<MockAgent> logger) : IChatAgent
{
    // sessionId -> the last order ID that customer mentioned (so "Has my order moved?" works).
    private readonly ConcurrentDictionary<string, string> lastOrderBySession = new();

    private static readonly string[] OrderPhrases =
        ["my order", "my package", "my parcel", "track", "status", "moved", "where is"];

    [GeneratedRegex(@"ORD-\d+", RegexOptions.IgnoreCase)]
    private static partial Regex OrderIdPattern();

    // The parent span. Tool spans created while it is open become its children.
    public Task<string> ReplyAsync(string sessionId, string message)
    {
        using var span = Telemetry.Source.StartActivity("agent.reply");
        span?.SetTag(Telemetry.SpanKind, "AGENT");
        span?.SetTag("session.id", sessionId);
        span?.SetTag(Telemetry.InputValue, message);

        var reply = Decide(sessionId, message);

        span?.SetTag(Telemetry.OutputValue, reply);
        return Task.FromResult(reply);
    }

    private string Decide(string sessionId, string message)
    {
        var match = OrderIdPattern().Match(message);
        if (match.Success)
        {
            var orderId = match.Value.ToUpperInvariant();
            lastOrderBySession[sessionId] = orderId;
            return AnswerOrder(orderId);
        }

        if (AsksAboutOrder(message))
        {
            return lastOrderBySession.TryGetValue(sessionId, out var remembered)
                ? AnswerOrder(remembered)
                : "Sure. What is your order ID? It looks like ORD-1001.";
        }

        return RunTool("SearchPolicy", message, tools.SearchPolicy);
    }

    private string AnswerOrder(string orderId)
    {
        var status = RunTool("GetOrderStatus", orderId, tools.GetOrderStatus);
        return status.StartsWith("No order found", StringComparison.Ordinal)
            ? status
            : $"Order {orderId} is {status}.";
    }

    // One place that runs a tool, logs it and records it as a span.
    private string RunTool(string toolName, string input, Func<string, string> tool)
    {
        using var span = Telemetry.Source.StartActivity($"tool.{toolName}");
        span?.SetTag(Telemetry.SpanKind, "TOOL");
        span?.SetTag(Telemetry.ToolName, toolName);
        span?.SetTag(Telemetry.InputValue, input);

        var result = tool(input);

        span?.SetTag(Telemetry.OutputValue, result);
        logger.LogInformation("TOOL CALL {Tool}({Input}) -> {Result}", toolName, input, result);
        return result;
    }

    private static bool AsksAboutOrder(string message) =>
        OrderPhrases.Any(p => message.Contains(p, StringComparison.OrdinalIgnoreCase));
}
