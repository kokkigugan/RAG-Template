using Rag.Core.Chunking;
using Rag.Core.Models;
using Rag.Core.Options;
using Xunit;

namespace Rag.Core.Tests;

public sealed class ChunkingTests
{
    [Fact]
    public void MarkdownChunker_PreservesHeadingHierarchy()
    {
        var doc = new ParsedDocument
        {
            Title = "Guide",
            Source = "guide.md",
            ContentType = "text/markdown",
            Sections =
            [
                new ParsedSection("""
                    # Architecture
                    Overview text about the system.

                    ## Retrieval
                    Hybrid search combines vector and keyword rankings.

                    ### RRF
                    Reciprocal rank fusion merges both ranked lists.
                    """)
            ]
        };

        var chunker = new RecursiveCharacterChunker(new ChunkingOptions
        {
            MaxChunkCharacters = 500,
            OverlapCharacters = 50,
            PreserveMarkdownHeadings = true
        });

        var chunks = chunker.Chunk(doc, "doc_1", "acme");

        Assert.Equal(3, chunks.Count);
        Assert.Equal("Architecture", chunks[0].HeadingPath);
        Assert.Equal("Architecture > Retrieval", chunks[1].HeadingPath);
        Assert.Equal("Architecture > Retrieval > RRF", chunks[2].HeadingPath);
        Assert.All(chunks, c => Assert.Equal("acme", c.TenantId));
    }

    [Fact]
    public void RecursiveChunker_SplitsLargeDocumentWithOverlap()
    {
        var paragraphs = Enumerable.Range(1, 15)
            .Select(i => $"Paragraph {i}: This is reusable .NET RAG documentation sentence number {i} with enough words to exceed the chunk size threshold.");
        var doc = new ParsedDocument
        {
            Title = "Large Doc",
            Source = "large.txt",
            ContentType = "text/plain",
            Sections = [new ParsedSection(string.Join("\n\n", paragraphs))]
        };

        var chunker = new RecursiveCharacterChunker(new ChunkingOptions
        {
            MaxChunkCharacters = 260,
            OverlapCharacters = 60,
            PreserveMarkdownHeadings = false
        });

        var chunks = chunker.Chunk(doc, "doc_large");

        Assert.True(chunks.Count > 4);
        Assert.All(chunks, c => Assert.True(c.Content.Length <= 260));
        Assert.Equal(Enumerable.Range(0, chunks.Count), chunks.Select(c => c.ChunkIndex));
    }

    [Fact]
    public void MarkdownChunker_IgnoresHashesInsideCodeFences()
    {
        var doc = new ParsedDocument
        {
            Title = "Code",
            Source = "code.md",
            ContentType = "text/markdown",
            Sections =
            [
                new ParsedSection("""
                    # Setup
                    Run the script:
                    ```bash
                    # Not a heading comment
                    dotnet run
                    ```
                    """)
            ]
        };

        var chunker = new RecursiveCharacterChunker(new ChunkingOptions { MaxChunkCharacters = 500, OverlapCharacters = 50 });
        var chunks = chunker.Chunk(doc, "doc_code");

        Assert.Single(chunks);
        Assert.Equal("Setup", chunks[0].HeadingPath);
    }
}
