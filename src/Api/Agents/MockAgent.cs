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

    public Task<string> ReplyAsync(string sessionId, string message)
    {
        var match = OrderIdPattern().Match(message);
        if (match.Success)
        {
            var orderId = match.Value.ToUpperInvariant();
            lastOrderBySession[sessionId] = orderId;
            return Task.FromResult(AnswerOrder(orderId));
        }

        if (AsksAboutOrder(message))
        {
            return Task.FromResult(
                lastOrderBySession.TryGetValue(sessionId, out var remembered)
                    ? AnswerOrder(remembered)
                    : "Sure. What is your order ID? It looks like ORD-1001.");
        }

        var answer = tools.SearchPolicy(message);
        logger.LogInformation("TOOL CALL SearchPolicy({Question}) -> {Result}", message, answer);
        return Task.FromResult(answer);
    }

    private string AnswerOrder(string orderId)
    {
        var status = tools.GetOrderStatus(orderId);
        logger.LogInformation("TOOL CALL GetOrderStatus({OrderId}) -> {Result}", orderId, status);
        return status.StartsWith("No order found", StringComparison.Ordinal)
            ? status
            : $"Order {orderId} is {status}.";
    }

    private static bool AsksAboutOrder(string message) =>
        OrderPhrases.Any(p => message.Contains(p, StringComparison.OrdinalIgnoreCase));
}
