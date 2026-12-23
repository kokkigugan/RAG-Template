namespace Rag.Core.Models;

/// <summary>
/// Controls retrieval behavior for vector, keyword, and hybrid search.
/// </summary>
public sealed record SearchOptions
{
    public int TopK { get; init; } = 5;
    public float MinScore { get; init; } = 0.0f;
    public string? TenantId { get; init; }
    public bool UseHybridSearch { get; init; } = true;
    public bool UseMmrReranking { get; init; } = true;
    public double MmrLambda { get; init; } = 0.7;
    public int CandidateMultiplier { get; init; } = 3;
    public IReadOnlyDictionary<string, string>? MetadataFilters { get; init; }
}

/// <summary>
/// Describes how a chunk matched a query.
/// </summary>
public enum RetrievalMode
{
    Vector,
    Keyword,
    Hybrid
}

/// <summary>
/// Represents a retrieved chunk with its similarity/ranking score and vector (when available for MMR).
/// </summary>
public sealed record SearchResult
{
    public required TextChunk Chunk { get; init; }
    public float Score { get; init; }
    public float? VectorScore { get; init; }
    public float? KeywordScore { get; init; }
    public RetrievalMode Mode { get; init; } = RetrievalMode.Vector;
    public ReadOnlyMemory<float>? Embedding { get; init; }
}
