using System.Text;
using System.Text.RegularExpressions;
using Microsoft.Extensions.Options;
using Rag.Core.Abstractions;
using Rag.Core.Models;
using Rag.Core.Options;

namespace Rag.Core.Chunking;

/// <summary>
/// Splits documents into overlapping chunks using markdown heading awareness (when enabled)
/// and recursive separator fallback (paragraphs -> lines -> sentences -> words -> characters).
/// </summary>
public sealed partial class RecursiveCharacterChunker : ITextChunker
{
    private readonly ChunkingOptions _options;

    private static readonly string[] Separators = ["\n\n", "\n", ". ", "? ", "! ", "; ", " "];

    public RecursiveCharacterChunker(IOptions<RagOptions> options)
        : this(options.Value.Chunking)
    {
    }

    public RecursiveCharacterChunker(ChunkingOptions options)
    {
        ArgumentNullException.ThrowIfNull(options);
        if (options.MaxChunkCharacters < 50)
        {
            throw new ArgumentOutOfRangeException(nameof(options), "MaxChunkCharacters must be at least 50.");
        }

        if (options.OverlapCharacters < 0 || options.OverlapCharacters >= options.MaxChunkCharacters)
        {
            throw new ArgumentOutOfRangeException(nameof(options), "OverlapCharacters must be >= 0 and less than MaxChunkCharacters.");
        }

        _options = options;
    }

    public IReadOnlyList<TextChunk> Chunk(ParsedDocument document, string documentId, string tenantId = "default")
    {
        ArgumentNullException.ThrowIfNull(document);
        var chunks = new List<TextChunk>();
        var isMarkdown = document.ContentType.Equals("text/markdown", StringComparison.OrdinalIgnoreCase) ||
                         document.Source.EndsWith(".md", StringComparison.OrdinalIgnoreCase) ||
                         document.Source.EndsWith(".markdown", StringComparison.OrdinalIgnoreCase);

        var chunkIndex = 0;

        foreach (var section in document.Sections)
        {
            if (string.IsNullOrWhiteSpace(section.Text))
            {
                continue;
            }

            var subSections = isMarkdown && _options.PreserveMarkdownHeadings
                ? SplitByMarkdownHeadings(section.Text, section.HeadingPath, section.PageNumber)
                : [section];

            foreach (var sub in subSections)
            {
                var pieces = SplitWithOverlap(sub.Text, _options.MaxChunkCharacters, _options.OverlapCharacters);
                foreach (var piece in pieces)
                {
                    var trimmed = piece.Trim();
                    if (string.IsNullOrWhiteSpace(trimmed))
                    {
                        continue;
                    }

                    chunks.Add(new TextChunk
                    {
                        Id = $"{documentId}:{chunkIndex:D4}",
                        DocumentId = documentId,
                        DocumentTitle = document.Title,
                        Source = document.Source,
                        TenantId = tenantId,
                        ChunkIndex = chunkIndex,
                        PageNumber = sub.PageNumber,
                        HeadingPath = sub.HeadingPath,
                        Content = trimmed,
                        EstimatedTokens = EstimateTokens(trimmed),
                        Metadata = new Dictionary<string, string>(document.Metadata)
                    });

                    chunkIndex++;
                }
            }
        }

        return chunks;
    }

    public static int EstimateTokens(string text) =>
        string.IsNullOrEmpty(text) ? 0 : Math.Max(1, (int)Math.Ceiling(text.Length / 4.0));

    private static List<ParsedSection> SplitByMarkdownHeadings(string text, string? baseHeading, int? pageNumber)
    {
        var lines = text.Split('\n');
        var result = new List<ParsedSection>();
        var headingStack = new List<(int Level, string Title)>();

        if (!string.IsNullOrWhiteSpace(baseHeading))
        {
            headingStack.Add((0, baseHeading));
        }

        var current = new StringBuilder();
        var inCodeFence = false;

        foreach (var rawLine in lines)
        {
            var line = rawLine.TrimEnd();
            if (line.TrimStart().StartsWith("```", StringComparison.Ordinal))
            {
                inCodeFence = !inCodeFence;
                current.AppendLine(rawLine);
                continue;
            }

            if (!inCodeFence)
            {
                var match = HeadingRegex().Match(line);
                if (match.Success)
                {
                    FlushSection(result, current, headingStack, pageNumber);
                    var level = match.Groups[1].Value.Length;
                    var title = match.Groups[2].Value.Trim();

                    headingStack.RemoveAll(h => h.Level >= level);
                    headingStack.Add((level, title));
                    current.AppendLine(rawLine);
                    continue;
                }
            }

            current.AppendLine(rawLine);
        }

        FlushSection(result, current, headingStack, pageNumber);
        return result.Count == 0 ? [new ParsedSection(text, pageNumber, baseHeading)] : result;
    }

    private static void FlushSection(
        List<ParsedSection> target,
        StringBuilder buffer,
        List<(int Level, string Title)> headingStack,
        int? pageNumber)
    {
        var text = buffer.ToString().Trim();
        buffer.Clear();
        if (string.IsNullOrWhiteSpace(text))
        {
            return;
        }

        var path = headingStack.Count > 0
            ? string.Join(" > ", headingStack.Select(h => h.Title))
            : null;

        target.Add(new ParsedSection(text, pageNumber, path));
    }

    private static List<string> SplitWithOverlap(string text, int maxChars, int overlapChars)
    {
        var normalized = text.Trim();
        if (normalized.Length <= maxChars)
        {
            return [normalized];
        }

        var atoms = RecursiveSplit(normalized, maxChars, 0);
        var chunks = new List<string>();
        var current = new StringBuilder();

        foreach (var atom in atoms)
        {
            if (current.Length == 0)
            {
                current.Append(atom);
                continue;
            }

            var needsSpace = !char.IsWhiteSpace(current[^1]) && !char.IsWhiteSpace(atom[0]);
            var projected = current.Length + (needsSpace ? 1 : 0) + atom.Length;

            if (projected <= maxChars)
            {
                if (needsSpace)
                {
                    current.Append(' ');
                }
                current.Append(atom);
            }
            else
            {
                var finished = current.ToString().Trim();
                if (!string.IsNullOrEmpty(finished))
                {
                    chunks.Add(finished);
                }

                current.Clear();
                if (overlapChars > 0 && finished.Length > 0)
                {
                    var tailStart = Math.Max(0, finished.Length - overlapChars);
                    var tail = finished[tailStart..];
                    var boundary = tail.IndexOf(' ');
                    if (boundary > 0 && boundary < tail.Length - 1)
                    {
                        tail = tail[(boundary + 1)..];
                    }

                    if (tail.Length + atom.Length + 1 <= maxChars)
                    {
                        current.Append(tail).Append(' ');
                    }
                }

                current.Append(atom);
            }
        }

        var last = current.ToString().Trim();
        if (!string.IsNullOrEmpty(last))
        {
            chunks.Add(last);
        }

        return chunks;
    }

    private static List<string> RecursiveSplit(string text, int maxChars, int separatorIndex)
    {
        var trimmed = text.Trim();
        if (trimmed.Length <= maxChars)
        {
            return string.IsNullOrEmpty(trimmed) ? [] : [trimmed];
        }

        if (separatorIndex >= Separators.Length)
        {
            // Hard character split fallback for giant unbroken tokens
            var slices = new List<string>();
            for (var i = 0; i < trimmed.Length; i += maxChars)
            {
                slices.Add(trimmed.Substring(i, Math.Min(maxChars, trimmed.Length - i)));
            }
            return slices;
        }

        var sep = Separators[separatorIndex];
        var parts = trimmed.Split(sep, StringSplitOptions.RemoveEmptyEntries);
        if (parts.Length <= 1)
        {
            return RecursiveSplit(trimmed, maxChars, separatorIndex + 1);
        }

        var result = new List<string>();
        foreach (var part in parts)
        {
            var restored = sep is ". " or "? " or "! " or "; "
                ? part + sep[0]
                : part;

            if (restored.Length <= maxChars)
            {
                result.Add(restored.Trim());
            }
            else
            {
                result.AddRange(RecursiveSplit(restored, maxChars, separatorIndex + 1));
            }
        }

        return result;
    }

    [GeneratedRegex(@"^(#{1,6})\s+(.+)$")]
    private static partial Regex HeadingRegex();
}
