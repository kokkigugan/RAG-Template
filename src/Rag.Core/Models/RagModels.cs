namespace Rag.Core.Models;

public sealed record ConversationTurn(string Role, string Content);

/// <summary>
/// Request payload for executing a grounded RAG query.
/// </summary>
public sealed record RagQuery
{
    public required string Question { get; init; }
    public IReadOnlyList<ConversationTurn>? History { get; init; }
    public SearchOptions Search { get; init; } = new();
    public string? SystemPromptOverride { get; init; }
    public float? Temperature { get; init; }
    public int? MaxOutputTokens { get; init; }
}

/// <summary>
/// A citation linking part of an answer back to a specific retrieved chunk.
/// </summary>
public sealed record Citation
{
    public required int Index { get; init; }
    public required string ChunkId { get; init; }
    public required string DocumentId { get; init; }
    public required string DocumentTitle { get; init; }
    public required string Source { get; init; }
    public int? PageNumber { get; init; }
    public string? HeadingPath { get; init; }
    public required string Snippet { get; init; }
    public float Score { get; init; }
    public RetrievalMode Mode { get; init; }
}

public sealed record RagMetrics
{
    public double RetrievalMs { get; init; }
    public double GenerationMs { get; init; }
    public double TotalMs { get; init; }
    public int RetrievedChunkCount { get; init; }
    public int ContextTokensEstimate { get; init; }
    public int? InputTokens { get; init; }
    public int? OutputTokens { get; init; }
    public string? Model { get; init; }
}

public sealed record RagResponse
{
    public required string Answer { get; init; }
    public required IReadOnlyList<Citation> Citations { get; init; }
    public required IReadOnlyList<SearchResult> RetrievedChunks { get; init; }
    public required RagMetrics Metrics { get; init; }
    public string EffectiveQuery { get; init; } = string.Empty;
}

/// <summary>
/// Server-sent event payloads emitted by streaming RAG queries.
/// </summary>
public sealed record RagStreamEvent
{
    public required string Type { get; init; } // "citations" | "delta" | "completed" | "error"
    public string? Delta { get; init; }
    public IReadOnlyList<Citation>? Citations { get; init; }
    public RagMetrics? Metrics { get; init; }
    public string? EffectiveQuery { get; init; }
    public string? Error { get; init; }

    public static RagStreamEvent CitationsEvent(IReadOnlyList<Citation> citations, string effectiveQuery) =>
        new() { Type = "citations", Citations = citations, EffectiveQuery = effectiveQuery };

    public static RagStreamEvent DeltaEvent(string delta) =>
        new() { Type = "delta", Delta = delta };

    public static RagStreamEvent CompletedEvent(RagMetrics metrics) =>
        new() { Type = "completed", Metrics = metrics };

    public static RagStreamEvent ErrorEvent(string error) =>
        new() { Type = "error", Error = error };
}

/// <summary>
/// Request payload for ingesting text or structured content directly.
/// </summary>
public sealed record IngestTextRequest
{
    public string? DocumentId { get; init; }
    public required string Title { get; init; }
    public required string Content { get; init; }
    public string? Source { get; init; }
    public string ContentType { get; init; } = "text/plain";
    public string TenantId { get; init; } = "default";
    public IReadOnlyDictionary<string, string>? Metadata { get; init; }
    public bool SkipIfUnchanged { get; init; } = true;
}

/// <summary>
/// Result returned after ingesting a document.
/// </summary>
public sealed record IngestionResult
{
    public required DocumentRecord Document { get; init; }
    public bool SkippedAsDuplicate { get; init; }
    public double DurationMs { get; init; }
}
