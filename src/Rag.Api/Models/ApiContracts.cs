using Rag.Core.Models;

namespace Rag.Api.Models;

public sealed record SearchApiRequest
{
    public required string Query { get; init; }
    public int TopK { get; init; } = 5;
    public float MinScore { get; init; } = 0.0f;
    public string? TenantId { get; init; }
    public bool UseHybridSearch { get; init; } = true;
    public bool UseMmrReranking { get; init; } = true;
    public double MmrLambda { get; init; } = 0.7;
    public IReadOnlyDictionary<string, string>? MetadataFilters { get; init; }
}

public sealed record SearchApiResponse
{
    public required string Query { get; init; }
    public required int Count { get; init; }
    public required IReadOnlyList<SearchResultDto> Results { get; init; }
}

public sealed record SearchResultDto
{
    public required string ChunkId { get; init; }
    public required string DocumentId { get; init; }
    public required string DocumentTitle { get; init; }
    public required string Source { get; init; }
    public string TenantId { get; init; } = "default";
    public int ChunkIndex { get; init; }
    public int? PageNumber { get; init; }
    public string? HeadingPath { get; init; }
    public required string Content { get; init; }
    public float Score { get; init; }
    public float? VectorScore { get; init; }
    public float? KeywordScore { get; init; }
    public string Mode { get; init; } = "Vector";
    public IReadOnlyDictionary<string, string> Metadata { get; init; } = new Dictionary<string, string>();
}

public sealed record SystemInfoResponse
{
    public required string Service { get; init; }
    public required string DotNetVersion { get; init; }
    public required string AiProvider { get; init; }
    public string? ProviderEndpoint { get; init; }
    public required string ChatModel { get; init; }
    public required string EmbeddingModel { get; init; }
    public required string VectorStore { get; init; }
    public required bool VectorStoreHealthy { get; init; }
    public required bool ProviderConfigured { get; init; }
    public required int IndexedDocuments { get; init; }
}
