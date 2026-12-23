using System.Text;
using Rag.Core.Parsing;
using Xunit;

namespace Rag.Core.Tests;

public sealed class ParsingTests
{
    [Fact]
    public async Task HtmlParser_StripsScriptsStylesAndExtractsTitle()
    {
        const string html = """
            <!doctype html>
            <html>
              <head>
                <title>RAG &amp; .NET Guide</title>
                <style>.hidden { display: none; }</style>
              </head>
              <body>
                <script>console.log('ignored');</script>
                <h1>Welcome</h1>
                <p>Retrieval-augmented generation improves grounding.</p>
              </body>
            </html>
            """;

        var parser = new HtmlDocumentParser();
        Assert.True(parser.CanParse("index.html", "text/html"));

        await using var stream = new MemoryStream(Encoding.UTF8.GetBytes(html));
        var parsed = await parser.ParseAsync(stream, "index.html", "text/html");

        Assert.Equal("RAG & .NET Guide", parsed.Title);
        Assert.DoesNotContain("console.log", parsed.FullText);
        Assert.DoesNotContain(".hidden", parsed.FullText);
        Assert.Contains("Retrieval-augmented generation", parsed.FullText);
    }

    [Fact]
    public async Task PlainTextParser_DetectsMarkdownAndNormalizesNewlines()
    {
        var parser = new PlainTextDocumentParser();
        Assert.True(parser.CanParse("notes.md", null));

        await using var stream = new MemoryStream(Encoding.UTF8.GetBytes("Line 1\r\nLine 2\rLine 3"));
        var parsed = await parser.ParseAsync(stream, "notes.md");

        Assert.Equal("text/markdown", parsed.ContentType);
        Assert.Equal("Line 1\nLine 2\nLine 3", parsed.FullText);
    }
}
