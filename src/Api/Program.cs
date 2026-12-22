using Api.Services;

var builder = WebApplication.CreateBuilder(args);

// Register SupportTools once; ASP.NET hands the same instance to every request.
builder.Services.AddSingleton<SupportTools>();
builder.Services.AddSingleton<PolicySearch>();

var app = builder.Build();

app.MapGet("/", () => "Hahaha");
app.MapGet("/health", () => "ok");

// GET /orders/ORD-1001 -> { "orderId": "ORD-1001", "status": "Shipped" }
app.MapGet("/orders/{id}", (string id, SupportTools tools) =>
    new { orderId = id, status = tools.GetOrderStatus(id) });

// GET /policy?q=how do I return an item -> { "query": "...", "answer": "Returns: ..." }
app.MapGet("/policy", (string q, PolicySearch policy) =>
    new { query = q, answer = policy.Search(q) });

app.MapPost("/chat", (ChatRequest request) =>
{
    return new { reply = $"You said: {request.Message}" };
});

app.Run();

record ChatRequest(string Message);
