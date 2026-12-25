using Api.Agents;
using Api.Foundry;
using Api;
using Api.Services;
using System.ClientModel;
using System.Text;
using Azure;
using Azure.AI.OpenAI;
using Azure.Identity;
using Azure.Monitor.OpenTelemetry.Exporter;
using Azure.Search.Documents;
using Azure.Search.Documents.Indexes;
using Microsoft.AspNetCore.Mvc;
using OpenTelemetry.Exporter;
using OpenTelemetry.Resources;
using OpenTelemetry.Trace;

var builder = WebApplication.CreateBuilder(args);

// Register SupportTools once; ASP.NET hands the same instance to every request.
builder.Services.AddSingleton<SupportTools>();
builder.Services.AddSingleton<PolicySearch>();

// Policy search (the retrieval step of RAG). With both Azure endpoints set, the SearchPolicy tool
// uses Azure AI Search (hybrid: keywords + meaning). Otherwise it keeps the local keyword search.
// No keys: both services accept your `az login` locally and the managed identity in Azure.
var searchEndpoint = builder.Configuration["AZURE_SEARCH_ENDPOINT"];
var openAiEndpoint = builder.Configuration["AZURE_OPENAI_ENDPOINT"];
var embeddingDeployment = builder.Configuration["EMBEDDING_DEPLOYMENT"] ?? "text-embedding-3-small";
var useAzureSearch = !string.IsNullOrWhiteSpace(searchEndpoint) && !string.IsNullOrWhiteSpace(openAiEndpoint);
if (useAzureSearch)
{
    // Fail at startup on a typo instead of silently falling back later.
    var searchUri = RequireHttpsUri("AZURE_SEARCH_ENDPOINT", searchEndpoint!);
    var openAiUri = RequireHttpsUri("AZURE_OPENAI_ENDPOINT", openAiEndpoint!);
    var credential = new DefaultAzureCredential();

    builder.Services.AddSingleton(new SearchClient(searchUri, AzureSearchPolicy.IndexName, credential));
    builder.Services.AddSingleton(new SearchIndexClient(searchUri, credential));
    builder.Services.AddSingleton(
        new AzureOpenAIClient(openAiUri, credential).GetEmbeddingClient(embeddingDeployment));
    builder.Services.AddSingleton<PolicyIndexer>();
    builder.Services.AddSingleton<AzureSearchPolicy>();
    builder.Services.AddSingleton<IPolicySearch>(sp => sp.GetRequiredService<AzureSearchPolicy>());
}
else
{
    builder.Services.AddSingleton<IPolicySearch>(sp => sp.GetRequiredService<PolicySearch>());
}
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
        // Our spans + the model-call spans (tokens) + ASP.NET Core request spans.
        tracing.AddSource(Telemetry.SourceName, Telemetry.ModelSourceName).AddAspNetCoreInstrumentation();
        // Before the exporters: processors run in order, so the type is set before export.
        tracing.AddProcessor(new LangfuseTypeProcessor());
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

// One-off setup command: build the Azure AI Search index and upload the policies.
//   dotnet run --project src/Api -- --create-policy-index
if (args.Contains("--create-policy-index"))
{
    var indexer = app.Services.GetService<PolicyIndexer>()
        ?? throw new InvalidOperationException(
            "Set AZURE_SEARCH_ENDPOINT and AZURE_OPENAI_ENDPOINT first (see .env.example).");
    Console.WriteLine($"Uploaded {indexer.Run()} policies to index '{AzureSearchPolicy.IndexName}'.");
    return;
}

// Say which search is live, so a missing setting is visible instead of silently ignored.
app.Logger.LogInformation("Policy search: {Mode}",
    useAzureSearch ? "Azure AI Search (hybrid)" : "local keyword search");

// The /upload page: off unless ENABLE_DOCUMENT_UPLOAD=true (see DocumentEndpoints.cs for why).
var documentUploadEnabled = app.Configuration.GetValue<bool>("ENABLE_DOCUMENT_UPLOAD");
app.Logger.LogInformation("Document upload: {State}", documentUploadEnabled ? "on" : "off");
app.MapDocumentEndpoints(documentUploadEnabled);

app.MapGet("/", () => "Hahaha");
app.MapGet("/health", () => "ok");

// GET /orders/ORD-1001 -> { "orderId": "ORD-1001", "status": "Shipped" }
app.MapGet("/orders/{id}", (string id, SupportTools tools) =>
    new { orderId = id, status = tools.GetOrderStatus(id) });

// GET /policy?q=how do I return an item -> { "query": "...", "answer": "Returns: ..." }
app.MapGet("/policy", (string q, IPolicySearch policy) =>
    new { query = q, answer = policy.Search(q) });

// GET /policy/compare?q=can I get my money back -> the same question through every search mode,
// to see where keyword search fails and vector/hybrid search succeeds. Needs Azure AI Search.
// [FromServices] is required: without it, ASP.NET sees an unregistered class (Azure not configured),
// guesses it is the request body, and fails EVERY endpoint on a GET.
app.MapGet("/policy/compare", (string q, PolicySearch keyword, [FromServices] AzureSearchPolicy? azure, ILogger<AzureSearchPolicy> log) =>
{
    const int MaxQueryLength = 200;
    const int CompareTop = 3;

    if (string.IsNullOrWhiteSpace(q) || q.Length > MaxQueryLength)
    {
        return Results.BadRequest(new { error = $"q is required (max {MaxQueryLength} characters)" });
    }

    if (azure is null)
    {
        return Results.Problem(
            "Azure AI Search is not configured (set AZURE_SEARCH_ENDPOINT and AZURE_OPENAI_ENDPOINT).",
            statusCode: 503);
    }

    try
    {
        return Results.Ok(new
        {
            query = q,
            localKeyword = keyword.Search(q),
            azureKeyword = azure.Query(q, SearchMode.Keyword, CompareTop),
            vector = azure.Query(q, SearchMode.Vector, CompareTop),
            hybrid = azure.Query(q, SearchMode.Hybrid, CompareTop),
        });
    }
    catch (Exception ex) when (ex is RequestFailedException or ClientResultException or AuthenticationFailedException)
    {
        log.LogError(ex, "Policy comparison failed for query {Query}", q);
        return Results.Problem("Azure AI Search is unavailable right now.", statusCode: 503);
    }
});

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

static Uri RequireHttpsUri(string settingName, string value) =>
    Uri.TryCreate(value, UriKind.Absolute, out var uri) && uri.Scheme == Uri.UriSchemeHttps
        ? uri
        : throw new InvalidOperationException(
            $"{settingName} must be a full https:// URL, for example https://name.search.windows.net.");

record ChatRequest(string Message, string? SessionId = null);
