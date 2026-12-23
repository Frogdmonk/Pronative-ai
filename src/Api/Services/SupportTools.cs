using System.Collections.Concurrent;
using System.Diagnostics.CodeAnalysis;
using System.Text.RegularExpressions;

namespace Api.Services;

// The tools the agent can call. The model (or the mock) only ASKS for a tool;
// this class is the code that actually runs it, and it checks every input itself.
public partial class SupportTools(IPolicySearch policySearch)
{
    // Must match the Returns policy text in PolicySearch.cs.
    private const int ReturnWindowDays = 30;
    private const int MaxTicketSummaryLength = 500;

    // DeliveredDaysAgo / EtaDays are relative, so the demo data never goes stale.
    private sealed record Order(
        string Id, string Status, string Items, decimal TotalInr,
        string? Tracking, int? DeliveredDaysAgo, int? EtaDays);

    private static readonly Order[] SeedOrders =
    [
        new Order("ORD-1001", "Shipped",    "Wireless headphones x1",  3499m, "TRK-77421", null, 3),
        new Order("ORD-1002", "Processing", "USB-C charging cable x2",  798m, null,        null, 5),
        new Order("ORD-1003", "Delivered",  "Phone case x1",            599m, "TRK-66310", 10,   null),
        new Order("ORD-1004", "Delivered",  "Bluetooth speaker x1",    2599m, "TRK-55102", 45,   null),
        // A spare Processing order for cancel tests, so the demo order ORD-1002 stays untouched.
        new Order("ORD-1005", "Processing", "Notebook set x3",          450m, null,        null, 6),
    ];

    // Instance state: a restart resets every order. Order records are immutable, so
    // cancelling stores a modified COPY (using `with`) rather than editing the original.
    private readonly ConcurrentDictionary<string, Order> orders =
        new(SeedOrders.ToDictionary(o => o.Id), StringComparer.OrdinalIgnoreCase);

    // Support tickets live in memory only: nobody reads them yet (a limit to raise).
    private readonly ConcurrentDictionary<string, string> tickets = new();
    private int lastTicketNumber = 1000;

    [GeneratedRegex(@"^ORD-\d{1,9}$", RegexOptions.IgnoreCase)]
    private static partial Regex OrderIdPattern();

    private static DateOnly Today() => DateOnly.FromDateTime(DateTime.UtcNow);

    // One place that validates an order ID and finds the order.
    private bool TryFindOrder(string? orderId, [NotNullWhen(true)] out Order? order, out string error)
    {
        order = null;
        var id = orderId?.Trim() ?? "";
        if (!OrderIdPattern().IsMatch(id))
        {
            error = "Invalid order ID. Order IDs look like ORD-1001.";
            return false;
        }

        if (!orders.TryGetValue(id, out order))
        {
            error = $"No order found with ID {id}";
            return false;
        }

        error = "";
        return true;
    }

    public string GetOrderStatus(string orderId) =>
        TryFindOrder(orderId, out var order, out var error) ? order.Status : error;

    public string GetOrderDetails(string orderId)
    {
        if (!TryFindOrder(orderId, out var order, out var error)) return error;

        var parts = new List<string>
        {
            $"Items: {order.Items}",
            $"Total: INR {order.TotalInr:0.00}",
            $"Status: {order.Status}",
        };
        if (order.Tracking is not null) parts.Add($"Tracking number: {order.Tracking}");
        if (order.EtaDays is int eta) parts.Add($"Estimated delivery: {Today().AddDays(eta):yyyy-MM-dd}");
        if (order.DeliveredDaysAgo is int ago) parts.Add($"Delivered on: {Today().AddDays(-ago):yyyy-MM-dd}");

        return $"Order {order.Id}: {string.Join("; ", parts)}.";
    }

    public string CheckReturnEligibility(string orderId)
    {
        if (!TryFindOrder(orderId, out var order, out var error)) return error;

        if (order.DeliveredDaysAgo is not int daysAgo)
        {
            return $"Order {order.Id} is {order.Status} and has not been delivered, so it cannot be returned yet.";
        }

        var daysLeft = ReturnWindowDays - daysAgo;
        return daysLeft >= 0
            ? $"Eligible: order {order.Id} was delivered {daysAgo} days ago and the {ReturnWindowDays}-day " +
              $"return window has {daysLeft} days left. Items must be unused and in original packaging."
            : $"Not eligible: order {order.Id} was delivered {daysAgo} days ago, outside the " +
              $"{ReturnWindowDays}-day return window.";
    }

    public string CreateSupportTicket(string summary)
    {
        var text = summary?.Trim() ?? "";
        if (text.Length == 0) return "A short description of the problem is needed to create a ticket.";
        if (text.Length > MaxTicketSummaryLength) text = text[..MaxTicketSummaryLength];

        var ticketId = $"TKT-{Interlocked.Increment(ref lastTicketNumber)}";
        tickets[ticketId] = text;
        return $"Ticket {ticketId} has been recorded for the support team.";
    }

    // The only tool that CHANGES state, so it checks everything itself.
    public string CancelOrder(string orderId, bool customerConfirmed)
    {
        if (!TryFindOrder(orderId, out var order, out var error)) return error;

        if (order.Status != "Processing")
        {
            return $"Order {order.Id} is {order.Status} and cannot be cancelled. " +
                   "Orders can only be cancelled before they ship; after delivery it can be returned instead.";
        }

        if (!customerConfirmed)
        {
            return $"Confirmation needed. Ask the customer to confirm that they want to cancel order " +
                   $"{order.Id} ({order.Items}). Only after they clearly say yes, call CancelOrder again " +
                   "with customerConfirmed set to true.";
        }

        // Atomic swap: succeeds only if nobody changed the order since we read it.
        var cancelled = order with { Status = "Cancelled" };
        return orders.TryUpdate(order.Id, cancelled, order)
            ? $"Order {order.Id} has been cancelled."
            : $"Order {order.Id} was just updated by another request. Its status is now {orders[order.Id].Status}.";
    }

    public string SearchPolicy(string question) => policySearch.Search(question);
}
