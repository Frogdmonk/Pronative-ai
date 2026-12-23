using Api.Agents;
using Api.Foundry;
using Api;
using Api.Services;
using System.Text;
using Azure.Monitor.OpenTelemetry.Exporter;
using OpenTelemetry.Exporter;
using OpenTelemetry.Resources;
using OpenTelemetry.Trace;

var builder = WebApplication.CreateBuilder(args);

// Register SupportTools once; ASP.NET hands the same instance to every request.
builder.Services.AddSingleton<SupportTools>();
builder.Services.AddSingleton<PolicySearch>();
// Program.cs only knows the IChatAgent interface. AGENT_MODE=foundry picks the real model;
// anything else keeps the rule-based mock, so the app still runs with no Azure at all.
if (string.Equals(builder.Configuration["AGENT_MODE"], "foundry", StringComparison.OrdinalIgnoreCase))
    builder.Services.AddSingleton<IChatAgent, FoundryAgent>();
else
    builder.Services.AddSingleton<IChatAgent, MockAgent>();

// Chat history: Cosmos DB when COSMOS_ENDPOINT is set (signs in with az login / managed identity),
// otherwise an in-memory list so the app still runs with no Azure at all.
var cosmosEndpoint = builder.Configuration["COSMOS_ENDPOINT"];
if (string.IsNullOrWhiteSpace(cosmosEndpoint))
    builder.Services.AddSingleton<IConversationStore, InMemoryConversationStore>();
else
    builder.Services.AddSingleton<IConversationStore>(_ => new CosmosConversationStore(cosmosEndpoint));

// Telemetry: listen to our own spans plus the automatic ASP.NET Core request spans.
// Spans print to the console only when TRACE_CONSOLE=true (they contain prompts).
var traceToConsole = builder.Configuration.GetValue<bool>("TRACE_CONSOLE");
builder.Services.AddOpenTelemetry()
    .ConfigureResource(r => r.AddService("support-agent-api"))
    .WithTracing(tracing =>
    {
        tracing.AddSource(Telemetry.SourceName).AddAspNetCoreInstrumentation();
        if (traceToConsole) tracing.AddConsoleExporter();

        // Azure Monitor (Application Insights): the same spans, for app health (HTTP 500s, latency).
        // The connection string contains an ingestion key, so it comes from the environment only.
        var appInsightsConnectionString = builder.Configuration["APPLICATIONINSIGHTS_CONNECTION_STRING"];
        if (!string.IsNullOrWhiteSpace(appInsightsConnectionString))
        {
            tracing.AddAzureMonitorTraceExporter(options => options.ConnectionString = appInsightsConnectionString);
        }

        // Langfuse takes OTLP over HTTP. Keys come from the environment (.env), never from code.
        var langfusePublicKey = builder.Configuration["LANGFUSE_PUBLIC_KEY"];
        var langfuseSecretKey = builder.Configuration["LANGFUSE_SECRET_KEY"];
        if (!string.IsNullOrWhiteSpace(langfusePublicKey) && !string.IsNullOrWhiteSpace(langfuseSecretKey))
        {
            var host = (builder.Configuration["LANGFUSE_HOST"] ?? "https://cloud.langfuse.com").TrimEnd('/');
            var basicAuth = Convert.ToBase64String(
                Encoding.UTF8.GetBytes($"{langfusePublicKey}:{langfuseSecretKey}"));
            tracing.AddOtlpExporter(options =>
            {
                options.Endpoint = new Uri($"{host}/api/public/otel/v1/traces");
                options.Protocol = OtlpExportProtocol.HttpProtobuf;
                options.Headers = $"Authorization=Basic {basicAuth},x-langfuse-ingestion-version=4";
            });
        }
    });

var app = builder.Build();

app.MapGet("/", () => "Hahaha");
app.MapGet("/health", () => "ok");

// GET /orders/ORD-1001 -> { "orderId": "ORD-1001", "status": "Shipped" }
app.MapGet("/orders/{id}", (string id, SupportTools tools) =>
    new { orderId = id, status = tools.GetOrderStatus(id) });

// GET /policy?q=how do I return an item -> { "query": "...", "answer": "Returns: ..." }
app.MapGet("/policy", (string q, PolicySearch policy) =>
    new { query = q, answer = policy.Search(q) });

// POST /chat  { "message": "...", "sessionId": "abc" }  ->  { "sessionId": "abc", "reply": "..." }
app.MapPost("/chat", async (ChatRequest request, IChatAgent agent, IConversationStore store, ILogger<IConversationStore> log) =>
{
    // Validate at the boundary: never pass unbounded client input on to the agent.
    const int MaxMessageLength = 1000;
    const int MaxSessionIdLength = 64;

    if (string.IsNullOrWhiteSpace(request.Message))
    {
        return Results.BadRequest(new { error = "message is required" });
    }

    if (request.Message.Length > MaxMessageLength)
    {
        return Results.BadRequest(new { error = $"message is too long (max {MaxMessageLength} characters)" });
    }

    var sessionId = string.IsNullOrWhiteSpace(request.SessionId)
        ? Guid.NewGuid().ToString("N")
        : request.SessionId;

    if (sessionId.Length > MaxSessionIdLength)
    {
        return Results.BadRequest(new { error = $"sessionId is too long (max {MaxSessionIdLength} characters)" });
    }

    var reply = await agent.ReplyAsync(sessionId, request.Message);

    // History is a bonus: if the database is down the customer still gets their answer.
    try
    {
        await store.AppendAsync(sessionId, "user", request.Message);
        await store.AppendAsync(sessionId, "assistant", reply);
    }
    catch (Exception ex)
    {
        log.LogError(ex, "Could not save chat history for session {SessionId}", sessionId);
    }

    return Results.Ok(new { sessionId, reply });
});

// GET /chat/abc/history -> { "sessionId": "abc", "messages": [ { role, text, createdAt }, ... ] }
app.MapGet("/chat/{sessionId}/history", async (string sessionId, IConversationStore store, ILogger<IConversationStore> log) =>
{
    if (sessionId.Length > 64)
    {
        return Results.BadRequest(new { error = "sessionId is too long (max 64 characters)" });
    }

    try
    {
        var messages = await store.GetAsync(sessionId);
        return Results.Ok(new { sessionId, messages = messages.Select(m => new { m.Role, m.Text, m.CreatedAt }) });
    }
    catch (Exception ex)
    {
        log.LogError(ex, "Could not load chat history for session {SessionId}", sessionId);
        return Results.Problem("History is unavailable right now.", statusCode: 503);
    }
});

app.Run();

record ChatRequest(string Message, string? SessionId = null);
