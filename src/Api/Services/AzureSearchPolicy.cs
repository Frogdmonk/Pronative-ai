using System.ClientModel;
using System.Diagnostics;
using System.Text.Json;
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
            // Visible in the trace too: an event on the surrounding tool span.
            Activity.Current?.AddEvent(new ActivityEvent("rag.fallback_to_keyword_search"));
            return fallback.Search(query);
        }
    }

    // Runs one search in the chosen mode and returns the best `top` policies, best first.
    // Traced as a RETRIEVER span with two children: embed the question, then search the index.
    public IReadOnlyList<PolicyHit> Query(string query, SearchMode mode, int top)
    {
        using var span = Telemetry.Source.StartActivity("rag.retrieve");
        span?.SetTag(Telemetry.SpanKind, "RETRIEVER");
        span?.SetTag(Telemetry.InputValue, query);
        span?.SetTag(Telemetry.LangfuseMetadataPrefix + "search_mode", mode.ToString());
        span?.SetTag(Telemetry.LangfuseMetadataPrefix + "index", IndexName);
        span?.SetTag(Telemetry.LangfuseMetadataPrefix + "top", top);

        try
        {
            var options = new SearchOptions { Size = top };
            options.Select.Add("title");
            options.Select.Add("content");

            if (mode != SearchMode.Keyword)
            {
                // Turn the question into numbers, then ask for the nearest policy vectors.
                var vectorQuery = new VectorizedQuery(EmbedQuery(query)) { KNearestNeighborsCount = top };
                vectorQuery.Fields.Add(VectorField);
                options.VectorSearch = new VectorSearchOptions();
                options.VectorSearch.Queries.Add(vectorQuery);
            }

            // Vector-only search sends no text; hybrid sends both and Azure merges the rankings.
            var searchText = mode == SearchMode.Vector ? null : query;
            var hits = SearchIndex(searchText, options, mode);

            span?.SetTag(Telemetry.OutputValue, DescribeHits(hits));
            for (var i = 0; i < hits.Count; i++)
            {
                // OpenInference names for retrieved documents, one set per hit.
                span?.SetTag($"retrieval.documents.{i}.document.id", hits[i].Title);
                span?.SetTag($"retrieval.documents.{i}.document.score", hits[i].Score);
                span?.SetTag($"retrieval.documents.{i}.document.content", hits[i].Text);
            }

            return hits;
        }
        catch (Exception ex)
        {
            span?.SetStatus(ActivityStatusCode.Error, ex.GetType().Name);
            throw; // the caller decides what to do (Search falls back to keywords)
        }
    }

    // EMBEDDING span: which model turned the question into a vector, and how many tokens it cost.
    private ReadOnlyMemory<float> EmbedQuery(string query)
    {
        using var span = Telemetry.Source.StartActivity("rag.embed_query");
        span?.SetTag(Telemetry.SpanKind, "EMBEDDING");
        span?.SetTag(Telemetry.InputValue, query);

        var result = embeddings.GenerateEmbeddings([query]).Value;
        // The model the service reports it used (the response, not our setting).
        span?.SetTag("gen_ai.response.model", result.Model);
        span?.SetTag("embedding.model_name", result.Model);
        var tokens = result.Usage.InputTokenCount;
        span?.SetTag("gen_ai.usage.input_tokens", tokens);
        span?.SetTag(Telemetry.LangfuseUsage, $$"""{"input":{{tokens}},"total":{{tokens}}}""");

        var vector = result[0].ToFloats();
        span?.SetTag(Telemetry.OutputValue, $"vector of {vector.Length} numbers");
        return vector;
    }

    // Plain span for the call to Azure AI Search itself.
    private IReadOnlyList<PolicyHit> SearchIndex(string? searchText, SearchOptions options, SearchMode mode)
    {
        using var span = Telemetry.Source.StartActivity("rag.search_index");
        span?.SetTag(Telemetry.InputValue, $"{mode} search, text: {searchText ?? "(none, vector only)"}");

        var response = search.Search<PolicyIndexDocument>(searchText, options);
        var hits = response.Value.GetResults()
            .Select(r => new PolicyHit(r.Document.Title, r.Document.Content, r.Score))
            .ToList();

        span?.SetTag(Telemetry.OutputValue, $"{hits.Count} result(s): {string.Join(", ", hits.Select(h => h.Title))}");
        return hits;
    }

    // What the retriever span shows as its output: each hit with its score, best first.
    public static string DescribeHits(IReadOnlyList<PolicyHit> hits) =>
        JsonSerializer.Serialize(hits.Select(h => new { title = h.Title, score = h.Score, text = h.Text }));

    public static string FormatHits(IReadOnlyList<PolicyHit> hits) =>
        hits.Count == 0
            ? NoMatch
            : string.Join("\n", hits.Select(h => PolicyDocuments.Format(h.Title, h.Text)));
}
