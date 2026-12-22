namespace Api.Services;

public class SupportTools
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
}