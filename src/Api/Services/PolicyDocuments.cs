namespace Api.Services;

// One policy. Keywords are used only by the keyword search (PolicySearch);
// the Azure index uses the Title and Text.
public sealed record PolicyDocument(string Id, string Title, string Text, string[] Keywords)
{
    // What we turn into an embedding: the title helps the model place the meaning.
    public string EmbeddingText => $"{Title}. {Text}";
}

// The single source of truth for store policies. Both searches read from here,
// so the keyword search and the Azure index can never drift apart.
public static class PolicyDocuments
{
    public static readonly IReadOnlyList<PolicyDocument> All =
    [
        new("returns", "Returns",
            "You can return an item within 30 days of delivery for a full refund, if it is unused and in its original packaging.",
            ["return", "returns", "refund", "refunds"]),

        new("cancellation", "Cancellation",
            "Orders can be cancelled free of charge before they ship. Once an order has shipped it cannot be cancelled; return it instead.",
            ["cancelled", "cancellation", "cancel", "cancelling"]),

        new("warranty", "Warranty",
            "All products carry a 12 month warranty against manufacturing defects. Damage caused by misuse is not covered.",
            ["warranty", "defect", "defects", "broken"]),

        new("shipping", "Shipping",
            "Standard shipping takes 3 to 5 business days. Express shipping takes 1 to 2 business days.",
            ["shipping", "delivery", "shipped"]),
    ];

    // The line the agent sees for one policy, for example "Returns: You can return ...".
    public static string Format(string title, string text) => $"{title}: {text}";
}
