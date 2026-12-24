using System.Text;
using System.Text.RegularExpressions;

namespace Api.Services;

// Splits a document into chunks small enough to embed and search one by one.
// Why chunk at all? One embedding per whole document blurs many topics into one vector, and the
// agent would get the whole file back. Small chunks = precise matches and short tool results.
public static partial class TextChunker
{
    // Paragraphs are kept whole when they fit; neighbours are packed together up to maxChars.
    // A paragraph longer than maxChars is cut at spaces (or hard-cut if it has none).
    public static IReadOnlyList<string> Chunk(string text, int maxChars)
    {
        ArgumentOutOfRangeException.ThrowIfLessThan(maxChars, 1);

        var paragraphs = BlankLine().Split(text.Replace("\r\n", "\n"))
            .Select(p => Whitespace().Replace(p, " ").Trim())
            .Where(p => p.Length > 0);

        var chunks = new List<string>();
        var current = new StringBuilder();
        foreach (var piece in paragraphs.SelectMany(p => SplitLong(p, maxChars)))
        {
            if (current.Length > 0 && current.Length + 1 + piece.Length > maxChars)
            {
                chunks.Add(current.ToString());
                current.Clear();
            }

            if (current.Length > 0) current.Append(' ');
            current.Append(piece);
        }

        if (current.Length > 0) chunks.Add(current.ToString());
        return chunks;
    }

    private static IEnumerable<string> SplitLong(string paragraph, int maxChars)
    {
        var rest = paragraph;
        while (rest.Length > maxChars)
        {
            var cut = rest.LastIndexOf(' ', maxChars);
            if (cut <= 0) cut = maxChars; // one very long "word": hard cut
            yield return rest[..cut].Trim();
            rest = rest[cut..].Trim();
        }

        if (rest.Length > 0) yield return rest;
    }

    [GeneratedRegex(@"\n\s*\n")]
    private static partial Regex BlankLine();

    [GeneratedRegex(@"\s+")]
    private static partial Regex Whitespace();
}
