using Rag.Core.Abstractions;
using Rag.Core.Models;
using UglyToad.PdfPig;

namespace Rag.Core.Parsing;

public sealed class PdfDocumentParser : IDocumentParser
{
    public bool CanParse(string fileName, string? contentType)
    {
        return Path.GetExtension(fileName).Equals(".pdf", StringComparison.OrdinalIgnoreCase) ||
               (contentType is not null && contentType.Equals("application/pdf", StringComparison.OrdinalIgnoreCase));
    }

    public Task<ParsedDocument> ParseAsync(
        Stream stream,
        string fileName,
        string? contentType = null,
        CancellationToken cancellationToken = default)
    {
        using var buffer = new MemoryStream();
        stream.CopyTo(buffer);
        buffer.Position = 0;

        using var document = PdfDocument.Open(buffer);
        var sections = new List<ParsedSection>();

        foreach (var page in document.GetPages())
        {
            cancellationToken.ThrowIfCancellationRequested();
            var text = PlainTextDocumentParser.NormalizeLineEndings(page.Text);
            if (!string.IsNullOrWhiteSpace(text))
            {
                sections.Add(new ParsedSection(text, PageNumber: page.Number));
            }
        }

        var metadata = new Dictionary<string, string>
        {
            ["page_count"] = document.NumberOfPages.ToString()
        };

        var title = !string.IsNullOrWhiteSpace(document.Information?.Title)
            ? document.Information.Title.Trim()
            : Path.GetFileNameWithoutExtension(fileName);

        return Task.FromResult(new ParsedDocument
        {
            Title = title,
            Source = fileName,
            ContentType = "application/pdf",
            Sections = sections,
            Metadata = metadata
        });
    }
}
