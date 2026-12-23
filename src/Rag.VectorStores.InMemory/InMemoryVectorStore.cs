using System.Collections.Concurrent;
using System.Text.Json;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using Rag.Core.Abstractions;
using Rag.Core.Models;
using Rag.Core.Retrieval;

namespace Rag.VectorStores.InMemory;

public sealed class InMemoryVectorStoreOptions
{
    public const string SectionName = "InMemoryStore";

    /// <summary>Optional path to persist vectors and documents as JSON across restarts.</summary>
    public string? PersistencePath { get; set; }
}

/// <summary>
/// Zero-setup thread-safe in-memory vector store with cosine similarity, BM25-like keyword search,
/// tenant isolation, metadata filtering, and optional JSON snapshot persistence.
/// Ideal for local development, CI, and unit/integration tests.
/// </summary>
public sealed class InMemoryVectorStore : IVectorStore
{
    private readonly InMemoryVectorStoreOptions _options;
    private readonly ILogger<InMemoryVectorStore>? _logger;
    private readonly ConcurrentDictionary<string, DocumentRecord> _documents = new(StringComparer.Ordinal);
    private readonly ConcurrentDictionary<string, StoredVector> _chunks = new(StringComparer.Ordinal);
    private readonly SemaphoreSlim _initLock = new(1, 1);
    private bool _initialized;

    public string ProviderName => "InMemory";

    public InMemoryVectorStore(
        IOptions<InMemoryVectorStoreOptions>? options = null,
        ILogger<InMemoryVectorStore>? logger = null)
    {
        _options = options?.Value ?? new InMemoryVectorStoreOptions();
        _logger = logger;
    }

    public async Task InitializeAsync(CancellationToken cancellationToken = default)
    {
        if (_initialized)
        {
            return;
        }

        await _initLock.WaitAsync(cancellationToken);
        try
        {
            if (_initialized)
            {
                return;
            }

            if (!string.IsNullOrWhiteSpace(_options.PersistencePath) && File.Exists(_options.PersistencePath))
            {
                await using var stream = File.OpenRead(_options.PersistencePath);
                var snapshot = await JsonSerializer.DeserializeAsync<StoreSnapshot>(stream, cancellationToken: cancellationToken);
                if (snapshot is not null)
                {
                    foreach (var doc in snapshot.Documents)
                    {
                        _documents[doc.Id] = doc;
                    }

                    foreach (var rec in snapshot.Chunks)
                    {
                        _chunks[rec.Chunk.Id] = new StoredVector(rec.Chunk, rec.Embedding, rec.ContentHash);
                    }

                    _logger?.LogInformation("Loaded {DocCount} documents and {ChunkCount} chunks from {Path}",
                        _documents.Count, _chunks.Count, _options.PersistencePath);
                }
            }

            _initialized = true;
        }
        finally
        {
            _initLock.Release();
        }
    }

    public async Task UpsertAsync(
        DocumentRecord document,
        IReadOnlyList<VectorRecord> records,
        CancellationToken cancellationToken = default)
    {
        await InitializeAsync(cancellationToken);

        // Remove previous chunks belonging to this document to prevent stale leftovers.
        var staleKeys = _chunks
            .Where(kv => kv.Value.Chunk.DocumentId == document.Id && kv.Value.Chunk.TenantId == document.TenantId)
            .Select(kv => kv.Key)
            .ToList();

        foreach (var key in staleKeys)
        {
            _chunks.TryRemove(key, out _);
        }

        _documents[document.Id] = document;
        foreach (var rec in records)
        {
            _chunks[rec.Chunk.Id] = new StoredVector(rec.Chunk, rec.Embedding.ToArray(), rec.ContentHash);
        }

        await PersistIfConfiguredAsync(cancellationToken);
    }

    public Task<IReadOnlyList<SearchResult>> SearchVectorAsync(
        ReadOnlyMemory<float> queryEmbedding,
        SearchOptions options,
        int limit,
        CancellationToken cancellationToken = default)
    {
        var results = _chunks.Values
            .Where(v => MatchesFilter(v.Chunk, options))
            .Select(v =>
            {
                var score = VectorMath.CosineSimilarity(queryEmbedding.Span, v.Embedding);
                return new SearchResult
                {
                    Chunk = v.Chunk,
                    Score = score,
                    VectorScore = score,
                    Mode = RetrievalMode.Vector,
                    Embedding = v.Embedding
                };
            })
            .OrderByDescending(r => r.Score)
            .Take(limit)
            .ToList();

        return Task.FromResult<IReadOnlyList<SearchResult>>(results);
    }

    public Task<IReadOnlyList<SearchResult>> SearchKeywordAsync(
        string queryText,
        SearchOptions options,
        int limit,
        CancellationToken cancellationToken = default)
    {
        var terms = LexicalScorer.Tokenize(queryText);
        if (terms.Count == 0)
        {
            return Task.FromResult<IReadOnlyList<SearchResult>>([]);
        }

        var candidates = _chunks.Values
            .Where(v => MatchesFilter(v.Chunk, options))
            .ToList();

        if (candidates.Count == 0)
        {
            return Task.FromResult<IReadOnlyList<SearchResult>>([]);
        }

        var avgLen = candidates.Average(v => Math.Max(1, v.Chunk.Content.Length / 5.0));

        var results = candidates
            .Select(v =>
            {
                var combinedText = string.IsNullOrWhiteSpace(v.Chunk.HeadingPath)
                    ? $"{v.Chunk.DocumentTitle} {v.Chunk.Content}"
                    : $"{v.Chunk.DocumentTitle} {v.Chunk.HeadingPath} {v.Chunk.Content}";
                var score = LexicalScorer.Score(terms, combinedText, avgLen);
                return new SearchResult
                {
                    Chunk = v.Chunk,
                    Score = score,
                    KeywordScore = score,
                    Mode = RetrievalMode.Keyword,
                    Embedding = v.Embedding
                };
            })
            .Where(r => r.Score > 0)
            .OrderByDescending(r => r.Score)
            .Take(limit)
            .ToList();

        return Task.FromResult<IReadOnlyList<SearchResult>>(results);
    }

    public Task<DocumentRecord?> GetDocumentAsync(
        string documentId,
        string? tenantId = null,
        CancellationToken cancellationToken = default)
    {
        if (!_documents.TryGetValue(documentId, out var doc))
        {
            return Task.FromResult<DocumentRecord?>(null);
        }

        if (!string.IsNullOrWhiteSpace(tenantId) && !string.Equals(doc.TenantId, tenantId, StringComparison.Ordinal))
        {
            return Task.FromResult<DocumentRecord?>(null);
        }

        return Task.FromResult<DocumentRecord?>(doc);
    }

    public Task<IReadOnlyList<DocumentRecord>> ListDocumentsAsync(
        string? tenantId = null,
        CancellationToken cancellationToken = default)
    {
        var query = _documents.Values.AsEnumerable();
        if (!string.IsNullOrWhiteSpace(tenantId))
        {
            query = query.Where(d => string.Equals(d.TenantId, tenantId, StringComparison.Ordinal));
        }

        return Task.FromResult<IReadOnlyList<DocumentRecord>>(
            query.OrderByDescending(d => d.IngestedAt).ToList());
    }

    public async Task<bool> DeleteDocumentAsync(
        string documentId,
        string? tenantId = null,
        CancellationToken cancellationToken = default)
    {
        var existing = await GetDocumentAsync(documentId, tenantId, cancellationToken);
        if (existing is null)
        {
            return false;
        }

        _documents.TryRemove(documentId, out _);
        var chunkKeys = _chunks
            .Where(kv => kv.Value.Chunk.DocumentId == documentId)
            .Select(kv => kv.Key)
            .ToList();

        foreach (var key in chunkKeys)
        {
            _chunks.TryRemove(key, out _);
        }

        await PersistIfConfiguredAsync(cancellationToken);
        return true;
    }

    public Task<bool> HealthCheckAsync(CancellationToken cancellationToken = default) =>
        Task.FromResult(true);

    private static bool MatchesFilter(TextChunk chunk, SearchOptions options)
    {
        if (!string.IsNullOrWhiteSpace(options.TenantId) &&
            !string.Equals(chunk.TenantId, options.TenantId, StringComparison.Ordinal))
        {
            return false;
        }

        if (options.MetadataFilters is { Count: > 0 })
        {
            foreach (var (key, value) in options.MetadataFilters)
            {
                if (!chunk.Metadata.TryGetValue(key, out var actual) ||
                    !string.Equals(actual, value, StringComparison.OrdinalIgnoreCase))
                {
                    return false;
                }
            }
        }

        return true;
    }

    private async Task PersistIfConfiguredAsync(CancellationToken cancellationToken)
    {
        if (string.IsNullOrWhiteSpace(_options.PersistencePath))
        {
            return;
        }

        var dir = Path.GetDirectoryName(_options.PersistencePath);
        if (!string.IsNullOrEmpty(dir))
        {
            Directory.CreateDirectory(dir);
        }

        var snapshot = new StoreSnapshot(
            _documents.Values.ToList(),
            _chunks.Values.Select(v => new SerializedVector(v.Chunk, v.Embedding, v.ContentHash)).ToList());

        var tempPath = $"{_options.PersistencePath}.tmp";
        await using (var stream = File.Create(tempPath))
        {
            await JsonSerializer.SerializeAsync(stream, snapshot, cancellationToken: cancellationToken);
        }

        File.Move(tempPath, _options.PersistencePath, overwrite: true);
    }

    private sealed record StoredVector(TextChunk Chunk, float[] Embedding, string? ContentHash);
    private sealed record SerializedVector(TextChunk Chunk, float[] Embedding, string? ContentHash);
    private sealed record StoreSnapshot(List<DocumentRecord> Documents, List<SerializedVector> Chunks);
}
