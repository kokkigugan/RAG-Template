namespace Rag.Core.Models;

/// <summary>
/// Represents an ingested source document before chunking.
/// </summary>
public sealed record DocumentRecord
{
    public required string Id { get; init; }
    public required string Title { get; init; }
    public required string Source { get; init; }
    public string ContentType { get; init; } = "text/plain";
    public string TenantId { get; init; } = "default";
    public required string ContentHash { get; init; }
    public int ChunkCount { get; init; }
    public long SizeBytes { get; init; }
    public DateTimeOffset IngestedAt { get; init; } = DateTimeOffset.UtcNow;
    public IReadOnlyDictionary<string, string> Metadata { get; init; } = new Dictionary<string, string>();
}

/// <summary>
/// Represents a document loaded from a parser (possibly broken into logical sections/pages).
/// </summary>
public sealed record ParsedDocument
{
    public required string Title { get; init; }
    public required string Source { get; init; }
    public required string ContentType { get; init; }
    public required IReadOnlyList<ParsedSection> Sections { get; init; }
    public IReadOnlyDictionary<string, string> Metadata { get; init; } = new Dictionary<string, string>();

    public string FullText => string.Join("\n\n", Sections.Select(s => s.Text));
}

/// <summary>
/// Represents a page, heading block, or logical section within a parsed document.
/// </summary>
public sealed record ParsedSection(
    string Text,
    int? PageNumber = null,
    string? HeadingPath = null);
