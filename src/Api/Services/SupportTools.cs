namespace Api.Services;

// The two tools the agent can call. The model (or the mock) only ASKS for a tool;
// this class is the code that actually runs it.
public class SupportTools(PolicySearch policySearch)
{
    private static readonly Dictionary<string, string> Orders = new(StringComparer.OrdinalIgnoreCase)
    {
        ["ORD-1001"] = "Shipped",
        ["ORD-1002"] = "Processing",
        ["ORD-1003"] = "Delivered",
    };

    public string GetOrderStatus(string orderId)
    {
        if (Orders.TryGetValue(orderId, out var status))
        {
            return status;
        }

        return $"No order found with ID {orderId}";
    }

    public string SearchPolicy(string question) => policySearch.Search(question);
}