namespace Api.Services;

// A tiny keyword search over the policies in PolicyDocuments.
// How it works: lower-case the question, split it into words, and score each
// policy by how many of the policy's keywords appear as whole words in the question.
// It cannot understand meaning: "money back" does not match "refund". That is what
// AzureSearchPolicy (vector + hybrid search) adds.
public class PolicySearch : IPolicySearch
{
    public string Search(string query)
    {
        var words = query
            .ToLowerInvariant()
            .Split([' ', '?', '.', ',', '!'], StringSplitOptions.RemoveEmptyEntries);

        var best = PolicyDocuments.All
            .Select(p => (Policy: p, Score: p.Keywords.Count(k => words.Contains(k))))
            .Where(x => x.Score > 0)
            .OrderByDescending(x => x.Score)
            .FirstOrDefault();

        return best.Policy is null
            ? "No matching policy found"
            : PolicyDocuments.Format(best.Policy.Title, best.Policy.Text);
    }
}
