using Api.Agents;
using Api.Services;

var builder = WebApplication.CreateBuilder(args);

// Register SupportTools once; ASP.NET hands the same instance to every request.
builder.Services.AddSingleton<SupportTools>();
builder.Services.AddSingleton<PolicySearch>();
// Program.cs only knows the IChatAgent interface. Swap MockAgent for the Foundry agent later.
builder.Services.AddSingleton<IChatAgent, MockAgent>();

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
app.MapPost("/chat", async (ChatRequest request, IChatAgent agent) =>
{
    if (string.IsNullOrWhiteSpace(request.Message))
    {
        return Results.BadRequest(new { error = "message is required" });
    }

    var sessionId = string.IsNullOrWhiteSpace(request.SessionId)
        ? Guid.NewGuid().ToString("N")
        : request.SessionId;

    var reply = await agent.ReplyAsync(sessionId, request.Message);
    return Results.Ok(new { sessionId, reply });
});

app.Run();

record ChatRequest(string Message, string? SessionId = null);
