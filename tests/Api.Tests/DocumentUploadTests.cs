using Api.Services;

namespace Api.Tests;

public sealed class DocumentUploadTests
{
    // ---- TextChunker ----

    [Fact]
    public void Chunk_KeepsShortParagraphsTogether()
    {
        var chunks = TextChunker.Chunk("First paragraph.\n\nSecond paragraph.", maxChars: 100);

        Assert.Equal(["First paragraph. Second paragraph."], chunks);
    }

    [Fact]
    public void Chunk_StartsANewChunkWhenTheNextParagraphDoesNotFit()
    {
        var chunks = TextChunker.Chunk("aaaa aaaa\r\n\r\nbbbb bbbb", maxChars: 15); // 9 + 1 + 9 = 19 > 15

        Assert.Equal(2, chunks.Count);
        Assert.Equal("aaaa aaaa", chunks[0]);
        Assert.Equal("bbbb bbbb", chunks[1]);
    }

    [Fact]
    public void Chunk_SplitsALongParagraphAtSpaces_AndNoChunkIsTooLong()
    {
        var text = string.Join(' ', Enumerable.Repeat("word", 100)); // 499 characters

        var chunks = TextChunker.Chunk(text, maxChars: 50);

        Assert.True(chunks.Count > 1);
        Assert.All(chunks, c => Assert.True(c.Length <= 50));
        Assert.All(chunks, c => Assert.DoesNotContain("wo rd", c));
        Assert.Equal(text, string.Join(' ', chunks));
    }

    [Fact]
    public void Chunk_HardCutsAWordLongerThanTheLimit()
    {
        var chunks = TextChunker.Chunk(new string('x', 45), maxChars: 20);

        Assert.Equal([20, 20, 5], chunks.Select(c => c.Length));
    }

    [Fact]
    public void Chunk_ReturnsNothingForBlankText()
    {
        Assert.Empty(TextChunker.Chunk(" \n\n \t ", maxChars: 100));
    }

    // ---- File checks ----

    [Theory]
    [InlineData("policy.txt")]
    [InlineData("POLICY.MD")]
    public void ValidateFile_AcceptsTextAndMarkdown(string fileName)
    {
        Assert.Null(DocumentUpload.ValidateFile(fileName, 100));
    }

    [Theory]
    [InlineData("policy.pdf", 100, "Only .txt and .md")]
    [InlineData("policy", 100, "Only .txt and .md")]
    [InlineData("policy.txt", 0, "empty")]
    [InlineData("policy.txt", DocumentUpload.MaxFileBytes + 1, "too large")]
    public void ValidateFile_RejectsBadFiles(string fileName, long length, string expected)
    {
        Assert.Contains(expected, DocumentUpload.ValidateFile(fileName, length));
    }

    // ---- Slugs and chunk ids ----

    [Theory]
    [InlineData("Gift cards", "gift-cards")]
    [InlineData("  Price Match -- Policy! ", "price-match-policy")]
    [InlineData("Über 2025", "ber-2025")]
    public void Slug_MakesAUrlSafeName(string title, string expected)
    {
        Assert.Equal(expected, DocumentUpload.Slug(title));
    }

    [Fact]
    public void Slug_IsCappedAtTheMaximumLength()
    {
        var slug = DocumentUpload.Slug(new string('a', 100));

        Assert.Equal(DocumentUpload.MaxSlugLength, slug.Length);
    }

    [Theory]
    [InlineData("gift-cards", true)]
    [InlineData("", false)]
    [InlineData("Gift-Cards", false)]
    [InlineData("gift--cards", false)]
    [InlineData("../returns", false)]
    public void IsValidSlug_OnlyAllowsLowercaseWordsJoinedByDashes(string slug, bool expected)
    {
        Assert.Equal(expected, DocumentUpload.IsValidSlug(slug));
    }

    [Fact]
    public void ChunkId_RoundTripsThroughSlugFromChunkId()
    {
        var id = DocumentUpload.ChunkId("gift-cards", 7);

        Assert.Equal("doc-gift-cards-007", id);
        Assert.Equal("gift-cards", DocumentUpload.SlugFromChunkId(id));
    }

    [Theory]
    [InlineData("returns")]
    [InlineData("doc-gift-cards")]
    [InlineData("doc--001")]
    public void SlugFromChunkId_IgnoresBuiltInPoliciesAndOddIds(string id)
    {
        Assert.Null(DocumentUpload.SlugFromChunkId(id));
    }

    [Fact]
    public void AllChunkIds_CoversEveryPossibleChunk()
    {
        var ids = DocumentUpload.AllChunkIds("gift-cards");

        Assert.Equal(DocumentUpload.MaxChunks, ids.Count);
        Assert.Equal("doc-gift-cards-000", ids[0]);
    }

    // ---- TryPrepare ----

    [Fact]
    public void TryPrepare_UsesTheFileNameWhenThereIsNoTitle()
    {
        var ok = DocumentUpload.TryPrepare("gift-cards.md", "", "Gift cards never expire.", out var document, out _);

        Assert.True(ok);
        Assert.Equal("gift-cards", document!.Title);
        Assert.Equal("gift-cards", document.Slug);
        Assert.Equal(["Gift cards never expire."], document.Chunks);
    }

    [Fact]
    public void TryPrepare_PrefersTheGivenTitle()
    {
        var ok = DocumentUpload.TryPrepare("x.txt", "  Gift cards ", "Text.", out var document, out _);

        Assert.True(ok);
        Assert.Equal("Gift cards", document!.Title);
        Assert.Equal("gift-cards", document.Slug);
    }

    [Theory]
    [InlineData("Text.", "!!!", "at least one letter")]
    [InlineData("   ", "Title", "no text")]
    [InlineData("bad\0bytes", "Title", "not UTF-8")]
    [InlineData("bad \uFFFD bytes", "Title", "not UTF-8")]
    public void TryPrepare_RejectsBadInput(string text, string title, string expected)
    {
        var ok = DocumentUpload.TryPrepare("a.txt", title, text, out var document, out var error);

        Assert.False(ok);
        Assert.Null(document);
        Assert.Contains(expected, error);
    }

    [Fact]
    public void TryPrepare_RejectsATitleThatIsTooLong()
    {
        var ok = DocumentUpload.TryPrepare("a.txt", new string('a', 81), "Text.", out _, out var error);

        Assert.False(ok);
        Assert.Contains("title is too long", error);
    }

    [Fact]
    public void TryPrepare_RejectsADocumentWithTooManyChunks()
    {
        var paragraph = new string('x', DocumentUpload.MaxChunkChars);
        var text = string.Join("\n\n", Enumerable.Repeat(paragraph, DocumentUpload.MaxChunks + 1));

        var ok = DocumentUpload.TryPrepare("a.txt", "Long", text, out _, out var error);

        Assert.False(ok);
        Assert.Contains("too long", error);
    }
}
