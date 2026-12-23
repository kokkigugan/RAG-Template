using System.Text;
using Rag.Core.Abstractions;
using Rag.Core.Models;

namespace Rag.Core.Parsing;

public sealed class PlainTextDocumentParser : IDocumentParser
{
    private static readonly HashSet<string> SupportedExtensions = new(StringComparer.OrdinalIgnoreCase)
    {
        ".txt", ".md", ".markdown", ".json", ".csv", ".log", ".yaml", ".yml", ".xml"
    };

    public bool CanParse(string fileName, string? contentType)
    {
        var ext = Path.GetExtension(fileName);
        if (SupportedExtensions.Contains(ext))
        {
            return true;
        }

        return contentType is not null &&
               (contentType.StartsWith("text/", StringComparison.OrdinalIgnoreCase) ||
                contentType.Equals("application/json", StringComparison.OrdinalIgnoreCase));
    }

    public async Task<ParsedDocument> ParseAsync(
        Stream stream,
        string fileName,
        string? contentType = null,
        CancellationToken cancellationToken = default)
    {
        using var reader = new StreamReader(stream, Encoding.UTF8, detectEncodingFromByteOrderMarks: true, leaveOpen: true);
        var text = await reader.ReadToEndAsync(cancellationToken);

        var ext = Path.GetExtension(fileName);
        var resolvedType = contentType ?? ext.ToLowerInvariant() switch
        {
            ".md" or ".markdown" => "text/markdown",
            ".json" => "application/json",
            ".csv" => "text/csv",
            _ => "text/plain"
        };

        return new ParsedDocument
        {
            Title = Path.GetFileNameWithoutExtension(fileName),
            Source = fileName,
            ContentType = resolvedType,
            Sections = [new ParsedSection(NormalizeLineEndings(text))]
        };
    }

    internal static string NormalizeLineEndings(string text) =>
        text.Replace("\r\n", "\n", StringComparison.Ordinal).Replace('\r', '\n').Trim();
}
