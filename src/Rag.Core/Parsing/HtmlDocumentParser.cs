using System.Net;
using System.Text;
using System.Text.RegularExpressions;
using Rag.Core.Abstractions;
using Rag.Core.Models;

namespace Rag.Core.Parsing;

public sealed partial class HtmlDocumentParser : IDocumentParser
{
    public bool CanParse(string fileName, string? contentType)
    {
        var ext = Path.GetExtension(fileName);
        return ext.Equals(".html", StringComparison.OrdinalIgnoreCase) ||
               ext.Equals(".htm", StringComparison.OrdinalIgnoreCase) ||
               (contentType is not null && contentType.Contains("text/html", StringComparison.OrdinalIgnoreCase));
    }

    public async Task<ParsedDocument> ParseAsync(
        Stream stream,
        string fileName,
        string? contentType = null,
        CancellationToken cancellationToken = default)
    {
        using var reader = new StreamReader(stream, Encoding.UTF8, detectEncodingFromByteOrderMarks: true, leaveOpen: true);
        var html = await reader.ReadToEndAsync(cancellationToken);

        var titleMatch = TitleRegex().Match(html);
        var title = titleMatch.Success
            ? WebUtility.HtmlDecode(titleMatch.Groups[1].Value).Trim()
            : Path.GetFileNameWithoutExtension(fileName);

        var cleaned = ScriptOrStyleRegex().Replace(html, " ");
        cleaned = BlockTagRegex().Replace(cleaned, "\n");
        cleaned = AllTagsRegex().Replace(cleaned, " ");
        cleaned = WebUtility.HtmlDecode(cleaned);
        cleaned = MultiWhitespaceRegex().Replace(cleaned, " ");
        cleaned = MultiNewlineRegex().Replace(cleaned, "\n\n").Trim();

        return new ParsedDocument
        {
            Title = string.IsNullOrWhiteSpace(title) ? Path.GetFileNameWithoutExtension(fileName) : title,
            Source = fileName,
            ContentType = "text/html",
            Sections = [new ParsedSection(cleaned)]
        };
    }

    [GeneratedRegex(@"<title[^>]*>(.*?)</title>", RegexOptions.IgnoreCase | RegexOptions.Singleline)]
    private static partial Regex TitleRegex();

    [GeneratedRegex(@"<(script|style|noscript)[^>]*>.*?</\1>", RegexOptions.IgnoreCase | RegexOptions.Singleline)]
    private static partial Regex ScriptOrStyleRegex();

    [GeneratedRegex(@"</?(p|div|br|li|h[1-6]|tr|section|article|header|footer|blockquote)[^>]*>", RegexOptions.IgnoreCase)]
    private static partial Regex BlockTagRegex();

    [GeneratedRegex(@"<[^>]+>")]
    private static partial Regex AllTagsRegex();

    [GeneratedRegex(@"[ \t]+")]
    private static partial Regex MultiWhitespaceRegex();

    [GeneratedRegex(@"\n{3,}")]
    private static partial Regex MultiNewlineRegex();
}
