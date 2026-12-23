using System.ClientModel;
using Azure;
using Azure.Identity;
using Azure.Search.Documents;
using Azure.Search.Documents.Models;
using OpenAI.Embeddings;

namespace Api.Services;

// RAG retrieval step: find the policies that best match the customer's question, using
// Azure AI Search. The agent then writes its answer from what this returns.
// Search is sync on purpose: the tools are sync, and both SDKs support sync calls.
public sealed class AzureSearchPolicy(
    SearchClient search,
    EmbeddingClient embeddings,
    PolicySearch fallback,
    ILogger<AzureSearchPolicy> logger) : IPolicySearch
{
    public const string IndexName = "policies";
    public const string VectorField = "contentVector";
    public const int EmbeddingDimensions = 1536; // text-embedding-3-small

    // Two policies, not one: the model gets a little context and picks what applies.
    private const int TopResults = 2;
    private const string NoMatch = "No matching policy found";

    public string Search(string query)
    {
        if (string.IsNullOrWhiteSpace(query)) return NoMatch;

        try
        {
            return FormatHits(Query(query, SearchMode.Hybrid, TopResults));
        }
        catch (Exception ex) when (
            ex is RequestFailedException or ClientResultException or AuthenticationFailedException)
        {
            // Azure is unreachable or we are not signed in: keep answering with keywords,
            // but say so loudly in the log, so a broken setup is not hidden.
            logger.LogWarning(ex, "Azure AI Search failed; using keyword search instead");
            return fallback.Search(query);
        }
    }

    // Runs one search in the chosen mode and returns the best `top` policies, best first.
    public IReadOnlyList<PolicyHit> Query(string query, SearchMode mode, int top)
    {
        var options = new SearchOptions { Size = top };
        options.Select.Add("title");
        options.Select.Add("content");

        if (mode != SearchMode.Keyword)
        {
            // Turn the question into numbers, then ask for the nearest policy vectors.
            ReadOnlyMemory<float> vector = embeddings.GenerateEmbedding(query).Value.ToFloats();
            var vectorQuery = new VectorizedQuery(vector) { KNearestNeighborsCount = top };
            vectorQuery.Fields.Add(VectorField);
            options.VectorSearch = new VectorSearchOptions();
            options.VectorSearch.Queries.Add(vectorQuery);
        }

        // Vector-only search sends no text; hybrid sends both and Azure merges the rankings.
        var searchText = mode == SearchMode.Vector ? null : query;
        var response = search.Search<PolicyIndexDocument>(searchText, options);

        return response.Value.GetResults()
            .Select(r => new PolicyHit(r.Document.Title, r.Document.Content, r.Score))
            .ToList();
    }

    public static string FormatHits(IReadOnlyList<PolicyHit> hits) =>
        hits.Count == 0
            ? NoMatch
            : string.Join("\n", hits.Select(h => PolicyDocuments.Format(h.Title, h.Text)));
}
