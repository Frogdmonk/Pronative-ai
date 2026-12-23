using Azure.Search.Documents;
using Azure.Search.Documents.Indexes;
using Azure.Search.Documents.Indexes.Models;
using OpenAI.Embeddings;

namespace Api.Services;

// Builds the Azure AI Search index and fills it with the policies. Run once with:
//   dotnet run --project src/Api -- --create-policy-index
// Safe to run again: it updates the index and overwrites the same 4 documents.
public sealed class PolicyIndexer(
    SearchIndexClient indexClient,
    SearchClient searchClient,
    EmbeddingClient embeddings)
{
    private const string VectorProfile = "policy-vector-profile";
    private const string VectorAlgorithm = "policy-hnsw";

    // The index = the "table": which fields exist and how each one can be searched.
    public static SearchIndex BuildIndex() => new(AzureSearchPolicy.IndexName)
    {
        Fields =
        {
            new SimpleField("id", SearchFieldDataType.String) { IsKey = true },
            // en.microsoft understands word forms, so "cancel" matches "cancelled".
            new SearchableField("title") { AnalyzerName = LexicalAnalyzerName.EnMicrosoft },
            new SearchableField("content") { AnalyzerName = LexicalAnalyzerName.EnMicrosoft },
            new VectorSearchField(
                AzureSearchPolicy.VectorField, AzureSearchPolicy.EmbeddingDimensions, VectorProfile),
        },
        VectorSearch = new VectorSearch
        {
            Profiles = { new VectorSearchProfile(VectorProfile, VectorAlgorithm) },
            Algorithms = { new HnswAlgorithmConfiguration(VectorAlgorithm) },
        },
    };

    // Pairs each policy with its embedding. The two lists must line up one to one.
    public static IReadOnlyList<PolicyIndexDocument> BuildDocuments(
        IReadOnlyList<PolicyDocument> policies, IReadOnlyList<float[]> vectors)
    {
        if (policies.Count != vectors.Count)
        {
            throw new ArgumentException(
                $"Got {vectors.Count} embeddings for {policies.Count} policies.", nameof(vectors));
        }

        return policies
            .Select((p, i) => new PolicyIndexDocument
            {
                Id = p.Id,
                Title = p.Title,
                Content = p.Text,
                ContentVector = vectors[i],
            })
            .ToList();
    }

    // Creates the index, embeds every policy, uploads them. Returns how many were uploaded.
    public int Run()
    {
        indexClient.CreateOrUpdateIndex(BuildIndex());

        var policies = PolicyDocuments.All;
        var result = embeddings.GenerateEmbeddings(policies.Select(p => p.EmbeddingText).ToList());
        var vectors = result.Value.Select(e => e.ToFloats().ToArray()).ToList();

        var documents = BuildDocuments(policies, vectors);
        searchClient.MergeOrUploadDocuments(documents);
        return documents.Count;
    }
}
