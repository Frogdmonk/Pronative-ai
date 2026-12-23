using Api.Services;

namespace Api.Tests;

// These tests need no Azure: they cover the pure parts (index shape, document building,
// formatting). The live search is checked by hand with /policy/compare.
public sealed class AzureSearchPolicyTests
{
    [Fact]
    public void FormatHits_SaysNoMatch_WhenThereAreNoHits()
    {
        var result = AzureSearchPolicy.FormatHits([]);

        Assert.Equal("No matching policy found", result);
    }

    [Fact]
    public void FormatHits_PutsOneLinePerHit_BestFirst()
    {
        PolicyHit[] hits =
        [
            new("Returns", "Return within 30 days.", 0.9),
            new("Cancellation", "Cancel before shipping.", 0.4),
        ];

        var lines = AzureSearchPolicy.FormatHits(hits).Split('\n');

        Assert.Equal(["Returns: Return within 30 days.", "Cancellation: Cancel before shipping."], lines);
    }

    [Fact]
    public void BuildIndex_HasTheFourFields_WithIdAsTheKey()
    {
        var index = PolicyIndexer.BuildIndex();

        Assert.Equal(AzureSearchPolicy.IndexName, index.Name);
        Assert.Equal(["id", "title", "content", "contentVector"], index.Fields.Select(f => f.Name));
        Assert.True(index.Fields.Single(f => f.Name == "id").IsKey);
    }

    [Fact]
    public void BuildIndex_VectorFieldMatchesTheEmbeddingSize()
    {
        var index = PolicyIndexer.BuildIndex();

        var vectorField = index.Fields.Single(f => f.Name == AzureSearchPolicy.VectorField);

        Assert.Equal(AzureSearchPolicy.EmbeddingDimensions, vectorField.VectorSearchDimensions);
    }

    [Fact]
    public void BuildDocuments_PairsEachPolicyWithItsOwnVector()
    {
        var policies = PolicyDocuments.All;
        var vectors = policies.Select((_, i) => new[] { (float)i }).ToList();

        var documents = PolicyIndexer.BuildDocuments(policies, vectors);

        Assert.Equal(policies.Count, documents.Count);
        for (var i = 0; i < policies.Count; i++)
        {
            Assert.Equal(policies[i].Id, documents[i].Id);
            Assert.Equal(policies[i].Title, documents[i].Title);
            Assert.Equal(policies[i].Text, documents[i].Content);
            Assert.NotNull(documents[i].ContentVector);
            Assert.Equal([(float)i], documents[i].ContentVector!);
        }
    }

    [Fact]
    public void BuildDocuments_Throws_WhenVectorCountDoesNotMatch()
    {
        var oneVector = new List<float[]> { new[] { 0f } };

        Assert.Throws<ArgumentException>(() => PolicyIndexer.BuildDocuments(PolicyDocuments.All, oneVector));
    }

    [Fact]
    public void PolicyDocuments_HaveUniqueIds()
    {
        var ids = PolicyDocuments.All.Select(p => p.Id).ToList();

        Assert.Equal(ids.Count, ids.Distinct().Count());
    }

    [Fact]
    public void EmbeddingText_StartsWithTheTitle()
    {
        var returns = PolicyDocuments.All.Single(p => p.Id == "returns");

        Assert.StartsWith("Returns. ", returns.EmbeddingText);
    }
}
