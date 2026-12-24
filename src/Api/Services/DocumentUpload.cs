using System.Text;
using System.Text.RegularExpressions;

namespace Api.Services;

// A document that passed every check and is ready to embed and index.
// Slug = a URL-safe name made from the title ("Gift cards" -> "gift-cards"); the chunk ids
// in the search index are built from it, so uploading the same title again replaces the old copy.
public sealed record UploadedDocument(string Title, string Slug, IReadOnlyList<string> Chunks);

// Rules for uploaded policy documents. Pure logic, no Azure, so every rule is unit-tested.
public static partial class DocumentUpload
{
    // 50 KB of text is about 12,000 tokens: under the embedding deployment's 20,000 tokens per minute.
    public const int MaxFileBytes = 50_000;
    public const int MaxRequestBytes = 60_000; // file + form fields
    public const int MaxChunkChars = 1000;
    public const int MaxChunks = 60;
    public const int MaxTitleLength = 80;
    public const int MaxSlugLength = 40;
    public const string ChunkIdPrefix = "doc-";

    private static readonly string[] AllowedExtensions = [".txt", ".md"];

    // Uploaded chunks get ids like doc-gift-cards-000, doc-gift-cards-001, ...
    // The built-in policies use plain ids (returns, shipping), so the two can never collide.
    public static string ChunkId(string slug, int index) => $"{ChunkIdPrefix}{slug}-{index:D3}";

    // All ids a document could have, for deleting every old chunk before a re-upload.
    public static IReadOnlyList<string> AllChunkIds(string slug) =>
        Enumerable.Range(0, MaxChunks).Select(i => ChunkId(slug, i)).ToList();

    // "doc-gift-cards-007" -> "gift-cards"; anything else (a built-in policy) -> null.
    public static string? SlugFromChunkId(string id)
    {
        var match = ChunkIdPattern().Match(id);
        return match.Success ? match.Groups[1].Value : null;
    }

    public static string Slug(string title)
    {
        var slug = NonAlphanumeric().Replace(title.ToLowerInvariant(), "-").Trim('-');
        if (slug.Length > MaxSlugLength) slug = slug[..MaxSlugLength].TrimEnd('-');
        return slug;
    }

    public static bool IsValidSlug(string slug) =>
        slug.Length is > 0 and <= MaxSlugLength && SlugPattern().IsMatch(slug);

    // Checks the file before reading it: name and size only.
    public static string? ValidateFile(string fileName, long length)
    {
        var extension = Path.GetExtension(fileName).ToLowerInvariant();
        if (!AllowedExtensions.Contains(extension))
            return "Only .txt and .md files can be uploaded.";
        if (length == 0)
            return "The file is empty.";
        if (length > MaxFileBytes)
            return $"The file is too large (max {MaxFileBytes / 1000} KB).";
        return null;
    }

    // Checks the text and the title, then chunks it. Same idea as int.TryParse:
    // true + document when it is fine, false + an error message for the user when it is not.
    public static bool TryPrepare(
        string fileName, string? title, string text, out UploadedDocument? document, out string error)
    {
        document = null;
        error = "";

        if (text.Contains('\0') || text.Contains('\uFFFD'))
        {
            error = "The file is not UTF-8 text.";
            return false;
        }

        var finalTitle = string.IsNullOrWhiteSpace(title)
            ? Path.GetFileNameWithoutExtension(fileName).Trim()
            : title.Trim();
        if (finalTitle.Length > MaxTitleLength)
        {
            error = $"The title is too long (max {MaxTitleLength} characters).";
            return false;
        }

        var slug = Slug(finalTitle);
        if (!IsValidSlug(slug))
        {
            error = "The title needs at least one letter or digit.";
            return false;
        }

        var chunks = TextChunker.Chunk(text, MaxChunkChars);
        if (chunks.Count == 0)
        {
            error = "The file has no text.";
            return false;
        }

        if (chunks.Count > MaxChunks)
        {
            error = $"The document is too long ({chunks.Count} chunks, max {MaxChunks}).";
            return false;
        }

        document = new UploadedDocument(finalTitle, slug, chunks);
        return true;
    }

    // Strict UTF-8: invalid bytes become \uFFFD, which TryPrepare rejects.
    public static async Task<string> ReadTextAsync(Stream stream, CancellationToken ct)
    {
        using var reader = new StreamReader(stream, new UTF8Encoding(false), detectEncodingFromByteOrderMarks: true);
        return await reader.ReadToEndAsync(ct);
    }

    [GeneratedRegex("[^a-z0-9]+")]
    private static partial Regex NonAlphanumeric();

    [GeneratedRegex("^[a-z0-9]+(-[a-z0-9]+)*$")]
    private static partial Regex SlugPattern();

    [GeneratedRegex("^doc-([a-z0-9]+(?:-[a-z0-9]+)*)-[0-9]{3}$")]
    private static partial Regex ChunkIdPattern();
}
