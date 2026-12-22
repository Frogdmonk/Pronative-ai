namespace Api.Services;

// A tiny keyword search over hard-coded policies.
// How it works: lower-case the question, split it into words, and score each
// policy by how many of the policy's keywords appear as whole words in the question.
public class PolicySearch
{
    private sealed record Policy(string Title, string Text, string[] Keywords);

    private static readonly Policy[] Policies =
    [
        new("Returns",
            "You can return an item within 30 days of delivery for a full refund, if it is unused and in its original packaging.",
            ["return", "returns", "refund", "refunds"]),

        new("Cancellation",
            "Orders can be cancelled free of charge before they ship. Once an order has shipped it cannot be cancelled; return it instead.",
            ["cancelled", "cancellation","cancel", "cancelling"]),

        new("Warranty",
            "All products carry a 12 month warranty against manufacturing defects. Damage caused by misuse is not covered.",
            ["warranty", "defect", "defects", "broken"]),

        new("Shipping",
            "Standard shipping takes 3 to 5 business days. Express shipping takes 1 to 2 business days.",
            ["shipping", "delivery", "shipped"]),
    ];

    public string Search(string query)
    {
        var words = query
            .ToLowerInvariant()
            .Split([' ', '?', '.', ',', '!'], StringSplitOptions.RemoveEmptyEntries);

        var best = Policies
            .Select(p => (Policy: p, Score: p.Keywords.Count(k => words.Contains(k))))
            .Where(x => x.Score > 0)
            .OrderByDescending(x => x.Score)
            .FirstOrDefault();

        return best.Policy is null
            ? "No matching policy found"
            : $"{best.Policy.Title}: {best.Policy.Text}";
    }
}
