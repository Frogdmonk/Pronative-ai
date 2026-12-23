using System.Collections.Concurrent;
using System.ComponentModel;
using Api.Agents;
using Api.Services;
using Azure.AI.Projects;
using Azure.Identity;
using Microsoft.Agents.AI;
using Microsoft.Extensions.AI;

namespace Api.Foundry;

// The real agent. A model hosted in Microsoft Foundry reads the customer's message and
// DECIDES which tool to call. Our code (SupportTools) EXECUTES the tool and hands the
// result back to the model, which writes the reply.
// Namespace is Api.Foundry, not Api.Azure, so it cannot shadow the Azure.* libraries.
public sealed class FoundryAgent : IChatAgent
{
    private const string Instructions =
        "You are a customer support agent for an online store. " +
        "Use GetOrderStatus for questions about an order, and SearchPolicy for questions about " +
        "returns, cancellation, warranty or shipping. Answer only from tool results. " +
        "If the customer refers to their order without an ID, reuse the order ID mentioned earlier " +
        "in this conversation; only ask for an ID if none has been given yet. " +
        "An order's status can change, so ALWAYS call GetOrderStatus again whenever the customer " +
        "asks about an order's status or progress, even if you already know an earlier result. " +
        "If a tool finds nothing, say so.";

    private readonly AIAgent agent;

    // sessionId -> that customer's conversation, so follow-ups like "Has my order moved?" work.
    private readonly ConcurrentDictionary<string, AgentSession> sessions = new();

    public FoundryAgent(SupportTools tools, IConfiguration config, ILogger<FoundryAgent> logger)
    {
        var endpoint = config["FOUNDRY_PROJECT_ENDPOINT"]
            ?? throw new InvalidOperationException("FOUNDRY_PROJECT_ENDPOINT is not set.");
        var model = config["FOUNDRY_MODEL"]
            ?? throw new InvalidOperationException("FOUNDRY_MODEL is not set.");

        // No key anywhere: DefaultAzureCredential uses your `az login` locally,
        // and a managed identity when deployed.
        var client = new AIProjectClient(new Uri(endpoint), new DefaultAzureCredential());

        agent = client.AsAIAgent(
            model: model,
            name: "SupportAgent",
            instructions: Instructions,
            tools:
            [
                AIFunctionFactory.Create(
                    ([Description("The order ID, for example ORD-1001")] string orderId) =>
                        Telemetry.RunTool(logger, "GetOrderStatus", orderId, tools.GetOrderStatus),
                    "GetOrderStatus",
                    "Gets the current status of a customer order."),
                AIFunctionFactory.Create(
                    ([Description("The customer's policy question")] string question) =>
                        Telemetry.RunTool(logger, "SearchPolicy", question, tools.SearchPolicy),
                    "SearchPolicy",
                    "Searches the store policies: returns, cancellation, warranty, shipping.")
            ]);
    }

    public async Task<string> ReplyAsync(string sessionId, string message)
    {
        using var span = Telemetry.Source.StartActivity("agent.reply");
        span?.SetTag(Telemetry.SpanKind, "AGENT");
        span?.SetTag("session.id", sessionId);
        span?.SetTag(Telemetry.InputValue, message);

        if (!sessions.TryGetValue(sessionId, out var session))
        {
            session = await agent.CreateSessionAsync();
            sessions[sessionId] = session;
        }

        var response = await agent.RunAsync(message, session);
        var reply = response.Text;

        span?.SetTag(Telemetry.OutputValue, reply);
        return reply;
    }
}
