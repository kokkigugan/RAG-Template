using System.Text;
using DocumentFormat.OpenXml.Packaging;
using DocumentFormat.OpenXml.Wordprocessing;
using Rag.Core.Abstractions;
using Rag.Core.Models;

namespace Rag.Core.Parsing;

public sealed class DocxDocumentParser : IDocumentParser
{
    private const string DocxMimeType = "application/vnd.openxmlformats-officedocument.wordprocessingml.document";

    public bool CanParse(string fileName, string? contentType)
    {
        return Path.GetExtension(fileName).Equals(".docx", StringComparison.OrdinalIgnoreCase) ||
               (contentType is not null && contentType.Equals(DocxMimeType, StringComparison.OrdinalIgnoreCase));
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

        using var wordDoc = WordprocessingDocument.Open(buffer, false);
        var body = wordDoc.MainDocumentPart?.Document?.Body;
        var sections = new List<ParsedSection>();
        var currentText = new StringBuilder();
        string? currentHeading = null;

        if (body is not null)
        {
            foreach (var element in body.Elements<Paragraph>())
            {
                cancellationToken.ThrowIfCancellationRequested();
                var text = element.InnerText.Trim();
                if (string.IsNullOrWhiteSpace(text))
                {
                    continue;
                }

                var styleId = element.ParagraphProperties?.ParagraphStyleId?.Val?.Value;
                if (styleId is not null && styleId.StartsWith("Heading", StringComparison.OrdinalIgnoreCase))
                {
                    if (currentText.Length > 0)
                    {
                        sections.Add(new ParsedSection(currentText.ToString().Trim(), HeadingPath: currentHeading));
                        currentText.Clear();
                    }

                    currentHeading = text;
                }
                else
                {
                    currentText.AppendLine(text);
                }
            }
        }

        if (currentText.Length > 0)
        {
            sections.Add(new ParsedSection(currentText.ToString().Trim(), HeadingPath: currentHeading));
        }

        return Task.FromResult(new ParsedDocument
        {
            Title = Path.GetFileNameWithoutExtension(fileName),
            Source = fileName,
            ContentType = DocxMimeType,
            Sections = sections
        });
    }
}
