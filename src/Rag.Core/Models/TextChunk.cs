namespace Rag.Core.Models;

/// <summary>
/// Represents a single retrievable chunk derived from a source document.
/// </summary>
public sealed record TextChunk
{
    public required string Id { get; init; }
    public required string DocumentId { get; init; }
    public required string DocumentTitle { get; init; }
    public required string Source { get; init; }
    public string TenantId { get; init; } = "default";
    public int ChunkIndex { get; init; }
    public int? PageNumber { get; init; }
    public string? HeadingPath { get; init; }
    public required string Content { get; init; }
    public int EstimatedTokens { get; init; }
    public DateTimeOffset CreatedAt { get; init; } = DateTimeOffset.UtcNow;
    public IReadOnlyDictionary<string, string> Metadata { get; init; } = new Dictionary<string, string>();
}

/// <summary>
/// A chunk paired with its dense embedding vector for storage and similarity search.
/// </summary>
public sealed record VectorRecord
{
    public required TextChunk Chunk { get; init; }
    public required ReadOnlyMemory<float> Embedding { get; init; }
    public string? ContentHash { get; init; }
}
