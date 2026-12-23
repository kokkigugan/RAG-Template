using Rag.Core.Models;

namespace Rag.Core.Abstractions;

/// <summary>
/// Pluggable storage contract for dense vector and optional lexical/hybrid retrieval.
/// Implement this interface to add a new vector database (e.g., Milvus, Weaviate, Chroma).
/// </summary>
public interface IVectorStore
{
    string ProviderName { get; }

    Task InitializeAsync(CancellationToken cancellationToken = default);

    Task UpsertAsync(
        DocumentRecord document,
        IReadOnlyList<VectorRecord> records,
        CancellationToken cancellationToken = default);

    Task<IReadOnlyList<SearchResult>> SearchVectorAsync(
        ReadOnlyMemory<float> queryEmbedding,
        SearchOptions options,
        int limit,
        CancellationToken cancellationToken = default);

    Task<IReadOnlyList<SearchResult>> SearchKeywordAsync(
        string queryText,
        SearchOptions options,
        int limit,
        CancellationToken cancellationToken = default);

    Task<DocumentRecord?> GetDocumentAsync(
        string documentId,
        string? tenantId = null,
        CancellationToken cancellationToken = default);

    Task<IReadOnlyList<DocumentRecord>> ListDocumentsAsync(
        string? tenantId = null,
        CancellationToken cancellationToken = default);

    Task<bool> DeleteDocumentAsync(
        string documentId,
        string? tenantId = null,
        CancellationToken cancellationToken = default);

    Task<bool> HealthCheckAsync(CancellationToken cancellationToken = default);
}
