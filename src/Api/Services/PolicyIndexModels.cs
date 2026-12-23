using System.Text.Json.Serialization;

namespace Api.Services;

// The three ways to ask Azure AI Search the same question (used to compare them).
//   Keyword: classic full-text search on the words (BM25 ranking)
//   Vector:  compare the MEANING of the question with the meaning of each policy
//   Hybrid:  run both, then merge the two rankings (what the agent uses)
public enum SearchMode { Keyword, Vector, Hybrid }

// One search result. Scores from different modes are not comparable with each other;
// only the ORDER inside one result list matters.
public sealed record PolicyHit(string Title, string Text, double? Score);

// One document in the Azure index. The JSON names must match the index fields exactly.
public sealed class PolicyIndexDocument
{
    [JsonPropertyName("id")] public string Id { get; set; } = "";
    [JsonPropertyName("title")] public string Title { get; set; } = "";
    [JsonPropertyName("content")] public string Content { get; set; } = "";

    // The embedding: a list of 1536 numbers that captures the meaning of the text.
    [JsonPropertyName("contentVector")] public float[]? ContentVector { get; set; }
}
