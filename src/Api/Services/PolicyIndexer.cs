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

    // Uploaded documents (POST /documents). Each chunk becomes its own search document with its
    // own embedding, in the same index as the built-in policies, so SearchPolicy finds them too.
    public async Task UploadDocumentAsync(UploadedDocument document, CancellationToken ct)
    {
        // Embed first: if the embedding call fails, the old copy is still in the index.
        var inputs = document.Chunks.Select(chunk => $"{document.Title}. {chunk}").ToList();
        var result = await embeddings.GenerateEmbeddingsAsync(inputs, cancellationToken: ct);
        var vectors = result.Value.Select(e => e.ToFloats().ToArray()).ToList();

        var chunkDocuments = document.Chunks
            .Select((chunk, i) => new PolicyDocument(
                DocumentUpload.ChunkId(document.Slug, i), document.Title, chunk, []))
            .ToList();
        var indexDocuments = BuildDocuments(chunkDocuments, vectors);

        // Same title uploaded again = replace: remove every old chunk (a shorter new version would
        // otherwise leave old chunks behind), then upload the new ones.
        await DeleteDocumentAsync(document.Slug, ct);
        await searchClient.MergeOrUploadDocumentsAsync(indexDocuments, cancellationToken: ct);
    }

    public async Task DeleteDocumentAsync(string slug, CancellationToken ct)
    {
        // Deleting an id that does not exist is not an error in Azure AI Search.
        await searchClient.DeleteDocumentsAsync("id", DocumentUpload.AllChunkIds(slug), cancellationToken: ct);
    }

    // Lists uploaded documents (not the built-in policies) with their chunk counts.
    public async Task<IReadOnlyList<UploadedDocumentInfo>> ListDocumentsAsync(CancellationToken ct)
    {
        const int MaxIndexDocuments = 1000; // one page; this small index holds far fewer
        var options = new SearchOptions { Size = MaxIndexDocuments, Select = { "id", "title" } };
        var response = await searchClient.SearchAsync<PolicyIndexDocument>("*", options, ct);

        var chunks = new List<(string Slug, string Title)>();
        await foreach (var hit in response.Value.GetResultsAsync().WithCancellation(ct))
        {
            var slug = DocumentUpload.SlugFromChunkId(hit.Document.Id);
            if (slug is not null) chunks.Add((slug, hit.Document.Title));
        }

        return chunks
            .GroupBy(c => c.Slug)
            .Select(g => new UploadedDocumentInfo(g.Key, g.First().Title, g.Count()))
            .OrderBy(d => d.Title, StringComparer.OrdinalIgnoreCase)
            .ToList();
    }
}

// What GET /documents and POST /documents return for each uploaded document.
public sealed record UploadedDocumentInfo(string Id, string Title, int Chunks);
