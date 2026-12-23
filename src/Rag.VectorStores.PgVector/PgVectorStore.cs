using System.Text.Json;
using System.Text.RegularExpressions;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using Npgsql;
using NpgsqlTypes;
using Pgvector;
using Pgvector.Npgsql;
using Rag.Core.Abstractions;
using Rag.Core.Models;

namespace Rag.VectorStores.PgVector;

/// <summary>
/// Production PostgreSQL + pgvector adapter featuring:
/// - Automatic pgvector extension &amp; HNSW cosine index provisioning
/// - Native PostgreSQL full-text search (tsvector + GIN index) for hybrid RRF
/// - JSONB metadata filtering &amp; tenant isolation
/// </summary>
public sealed partial class PgVectorStore : IVectorStore, IAsyncDisposable
{
    private readonly PgVectorOptions _options;
    private readonly ILogger<PgVectorStore> _logger;
    private readonly NpgsqlDataSource _dataSource;
    private readonly string _chunksTable;
    private readonly string _docsTable;
    private readonly SemaphoreSlim _initLock = new(1, 1);
    private bool _initialized;

    public string ProviderName => "PgVector";

    public PgVectorStore(
        IOptions<PgVectorOptions> options,
        ILogger<PgVectorStore> logger)
    {
        _options = options.Value;
        _logger = logger;

        if (string.IsNullOrWhiteSpace(_options.ConnectionString))
        {
            throw new InvalidOperationException("PgVector:ConnectionString is required when VectorStore:Provider is 'PgVector'.");
        }

        if (!SafeIdentifierRegex().IsMatch(_options.TableName))
        {
            throw new InvalidOperationException("PgVector:TableName may only contain letters, numbers, and underscores.");
        }

        _chunksTable = _options.TableName.ToLowerInvariant();
        _docsTable = $"{_chunksTable}_documents";

        var builder = new NpgsqlDataSourceBuilder(_options.ConnectionString);
        builder.UseVector();
        _dataSource = builder.Build();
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

            await using var conn = await _dataSource.OpenConnectionAsync(cancellationToken);

            var ddl = $$"""
                CREATE EXTENSION IF NOT EXISTS vector;

                CREATE TABLE IF NOT EXISTS {{_docsTable}} (
                    id TEXT PRIMARY KEY,
                    tenant_id TEXT NOT NULL,
                    title TEXT NOT NULL,
                    source TEXT NOT NULL,
                    content_type TEXT NOT NULL,
                    content_hash TEXT NOT NULL,
                    chunk_count INTEGER NOT NULL,
                    size_bytes BIGINT NOT NULL,
                    ingested_at TIMESTAMPTZ NOT NULL,
                    metadata JSONB NOT NULL DEFAULT '{}'::jsonb
                );

                CREATE INDEX IF NOT EXISTS ix_{{_docsTable}}_tenant ON {{_docsTable}} (tenant_id);

                CREATE TABLE IF NOT EXISTS {{_chunksTable}} (
                    id TEXT PRIMARY KEY,
                    document_id TEXT NOT NULL REFERENCES {{_docsTable}}(id) ON DELETE CASCADE,
                    tenant_id TEXT NOT NULL,
                    document_title TEXT NOT NULL,
                    source TEXT NOT NULL,
                    chunk_index INTEGER NOT NULL,
                    page_number INTEGER NULL,
                    heading_path TEXT NULL,
                    content TEXT NOT NULL,
                    estimated_tokens INTEGER NOT NULL,
                    created_at TIMESTAMPTZ NOT NULL,
                    metadata JSONB NOT NULL DEFAULT '{}'::jsonb,
                    embedding vector({{_options.VectorDimensions}}) NOT NULL,
                    search_tsv tsvector GENERATED ALWAYS AS (
                        to_tsvector('english', coalesce(document_title, '') || ' ' || coalesce(heading_path, '') || ' ' || coalesce(content, ''))
                    ) STORED
                );

                CREATE INDEX IF NOT EXISTS ix_{{_chunksTable}}_tenant ON {{_chunksTable}} (tenant_id);
                CREATE INDEX IF NOT EXISTS ix_{{_chunksTable}}_document ON {{_chunksTable}} (document_id);
                CREATE INDEX IF NOT EXISTS ix_{{_chunksTable}}_metadata ON {{_chunksTable}} USING GIN (metadata);
                CREATE INDEX IF NOT EXISTS ix_{{_chunksTable}}_tsv ON {{_chunksTable}} USING GIN (search_tsv);
                CREATE INDEX IF NOT EXISTS ix_{{_chunksTable}}_embedding_hnsw ON {{_chunksTable}} USING hnsw (embedding vector_cosine_ops);
                """;

            await using var cmd = new NpgsqlCommand(ddl, conn);
            await cmd.ExecuteNonQueryAsync(cancellationToken);

            _logger.LogInformation("Initialized pgvector schema ({DocsTable}, {ChunksTable}, {Dims} dims)",
                _docsTable, _chunksTable, _options.VectorDimensions);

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

        await using var conn = await _dataSource.OpenConnectionAsync(cancellationToken);
        await using var tx = await conn.BeginTransactionAsync(cancellationToken);

        // Delete existing document row (cascades to old chunks).
        await using (var del = new NpgsqlCommand($"DELETE FROM {_docsTable} WHERE id = @id", conn, tx))
        {
            del.Parameters.AddWithValue("id", document.Id);
            await del.ExecuteNonQueryAsync(cancellationToken);
        }

        const string insertDocCols = "(id, tenant_id, title, source, content_type, content_hash, chunk_count, size_bytes, ingested_at, metadata)";
        await using (var insDoc = new NpgsqlCommand(
            $"INSERT INTO {_docsTable} {insertDocCols} VALUES (@id, @tenant, @title, @source, @ctype, @hash, @chunks, @size, @at, @meta)",
            conn, tx))
        {
            insDoc.Parameters.AddWithValue("id", document.Id);
            insDoc.Parameters.AddWithValue("tenant", document.TenantId);
            insDoc.Parameters.AddWithValue("title", document.Title);
            insDoc.Parameters.AddWithValue("source", document.Source);
            insDoc.Parameters.AddWithValue("ctype", document.ContentType);
            insDoc.Parameters.AddWithValue("hash", document.ContentHash);
            insDoc.Parameters.AddWithValue("chunks", document.ChunkCount);
            insDoc.Parameters.AddWithValue("size", document.SizeBytes);
            insDoc.Parameters.AddWithValue("at", document.IngestedAt);
            insDoc.Parameters.Add("meta", NpgsqlDbType.Jsonb).Value = JsonSerializer.Serialize(document.Metadata);
            await insDoc.ExecuteNonQueryAsync(cancellationToken);
        }

        var insertChunkSql = $"""
            INSERT INTO {_chunksTable}
                (id, document_id, tenant_id, document_title, source, chunk_index, page_number, heading_path, content, estimated_tokens, created_at, metadata, embedding)
            VALUES
                (@id, @doc_id, @tenant, @title, @source, @idx, @page, @heading, @content, @tokens, @at, @meta, @embedding)
            """;

        foreach (var rec in records)
        {
            var c = rec.Chunk;
            await using var insChunk = new NpgsqlCommand(insertChunkSql, conn, tx);
            insChunk.Parameters.AddWithValue("id", c.Id);
            insChunk.Parameters.AddWithValue("doc_id", c.DocumentId);
            insChunk.Parameters.AddWithValue("tenant", c.TenantId);
            insChunk.Parameters.AddWithValue("title", c.DocumentTitle);
            insChunk.Parameters.AddWithValue("source", c.Source);
            insChunk.Parameters.AddWithValue("idx", c.ChunkIndex);
            insChunk.Parameters.AddWithValue("page", (object?)c.PageNumber ?? DBNull.Value);
            insChunk.Parameters.AddWithValue("heading", (object?)c.HeadingPath ?? DBNull.Value);
            insChunk.Parameters.AddWithValue("content", c.Content);
            insChunk.Parameters.AddWithValue("tokens", c.EstimatedTokens);
            insChunk.Parameters.AddWithValue("at", c.CreatedAt);
            insChunk.Parameters.Add("meta", NpgsqlDbType.Jsonb).Value = JsonSerializer.Serialize(c.Metadata);
            insChunk.Parameters.AddWithValue("embedding", new Vector(rec.Embedding.ToArray()));
            await insChunk.ExecuteNonQueryAsync(cancellationToken);
        }

        await tx.CommitAsync(cancellationToken);
    }

    public async Task<IReadOnlyList<SearchResult>> SearchVectorAsync(
        ReadOnlyMemory<float> queryEmbedding,
        SearchOptions options,
        int limit,
        CancellationToken cancellationToken = default)
    {
        await InitializeAsync(cancellationToken);

        await using var conn = await _dataSource.OpenConnectionAsync(cancellationToken);
        var (whereSql, parameters) = BuildWhereClause(options);

        var sql = $"""
            SELECT id, document_id, tenant_id, document_title, source, chunk_index, page_number,
                   heading_path, content, estimated_tokens, created_at, metadata, embedding,
                   1 - (embedding <=> @query) AS score
            FROM {_chunksTable}
            {whereSql}
            ORDER BY embedding <=> @query
            LIMIT @limit
            """;

        await using var cmd = new NpgsqlCommand(sql, conn);
        cmd.Parameters.AddWithValue("query", new Vector(queryEmbedding.ToArray()));
        cmd.Parameters.AddWithValue("limit", Math.Max(1, limit));
        foreach (var p in parameters)
        {
            cmd.Parameters.Add(p);
        }

        var results = new List<SearchResult>();
        await using var reader = await cmd.ExecuteReaderAsync(cancellationToken);
        while (await reader.ReadAsync(cancellationToken))
        {
            var score = (float)reader.GetDouble(13);
            var vec = reader.GetFieldValue<Vector>(12);
            results.Add(new SearchResult
            {
                Chunk = ReadChunk(reader),
                Score = score,
                VectorScore = score,
                Mode = RetrievalMode.Vector,
                Embedding = vec.ToArray()
            });
        }

        return results;
    }

    public async Task<IReadOnlyList<SearchResult>> SearchKeywordAsync(
        string queryText,
        SearchOptions options,
        int limit,
        CancellationToken cancellationToken = default)
    {
        await InitializeAsync(cancellationToken);

        await using var conn = await _dataSource.OpenConnectionAsync(cancellationToken);
        var (whereSql, parameters) = BuildWhereClause(options);
        var ftsPredicate = "search_tsv @@ websearch_to_tsquery('english', @query_text)";
        var combinedWhere = string.IsNullOrEmpty(whereSql)
            ? $"WHERE {ftsPredicate}"
            : $"{whereSql} AND {ftsPredicate}";

        var sql = $"""
            SELECT id, document_id, tenant_id, document_title, source, chunk_index, page_number,
                   heading_path, content, estimated_tokens, created_at, metadata, embedding,
                   ts_rank_cd(search_tsv, websearch_to_tsquery('english', @query_text)) AS score
            FROM {_chunksTable}
            {combinedWhere}
            ORDER BY score DESC
            LIMIT @limit
            """;

        await using var cmd = new NpgsqlCommand(sql, conn);
        cmd.Parameters.AddWithValue("query_text", queryText);
        cmd.Parameters.AddWithValue("limit", Math.Max(1, limit));
        foreach (var p in parameters)
        {
            cmd.Parameters.Add(p);
        }

        var results = new List<SearchResult>();
        await using var reader = await cmd.ExecuteReaderAsync(cancellationToken);
        while (await reader.ReadAsync(cancellationToken))
        {
            var rawRank = reader.GetFloat(13);
            var normScore = rawRank / (rawRank + 1.0f);
            var vec = reader.GetFieldValue<Vector>(12);
            results.Add(new SearchResult
            {
                Chunk = ReadChunk(reader),
                Score = normScore,
                KeywordScore = normScore,
                Mode = RetrievalMode.Keyword,
                Embedding = vec.ToArray()
            });
        }

        return results;
    }

    public async Task<DocumentRecord?> GetDocumentAsync(
        string documentId,
        string? tenantId = null,
        CancellationToken cancellationToken = default)
    {
        await InitializeAsync(cancellationToken);

        await using var conn = await _dataSource.OpenConnectionAsync(cancellationToken);
        var sql = string.IsNullOrWhiteSpace(tenantId)
            ? $"SELECT id, tenant_id, title, source, content_type, content_hash, chunk_count, size_bytes, ingested_at, metadata FROM {_docsTable} WHERE id = @id"
            : $"SELECT id, tenant_id, title, source, content_type, content_hash, chunk_count, size_bytes, ingested_at, metadata FROM {_docsTable} WHERE id = @id AND tenant_id = @tenant";

        await using var cmd = new NpgsqlCommand(sql, conn);
        cmd.Parameters.AddWithValue("id", documentId);
        if (!string.IsNullOrWhiteSpace(tenantId))
        {
            cmd.Parameters.AddWithValue("tenant", tenantId);
        }

        await using var reader = await cmd.ExecuteReaderAsync(cancellationToken);
        return await reader.ReadAsync(cancellationToken) ? ReadDocument(reader) : null;
    }

    public async Task<IReadOnlyList<DocumentRecord>> ListDocumentsAsync(
        string? tenantId = null,
        CancellationToken cancellationToken = default)
    {
        await InitializeAsync(cancellationToken);

        await using var conn = await _dataSource.OpenConnectionAsync(cancellationToken);
        var sql = string.IsNullOrWhiteSpace(tenantId)
            ? $"SELECT id, tenant_id, title, source, content_type, content_hash, chunk_count, size_bytes, ingested_at, metadata FROM {_docsTable} ORDER BY ingested_at DESC"
            : $"SELECT id, tenant_id, title, source, content_type, content_hash, chunk_count, size_bytes, ingested_at, metadata FROM {_docsTable} WHERE tenant_id = @tenant ORDER BY ingested_at DESC";

        await using var cmd = new NpgsqlCommand(sql, conn);
        if (!string.IsNullOrWhiteSpace(tenantId))
        {
            cmd.Parameters.AddWithValue("tenant", tenantId);
        }

        var list = new List<DocumentRecord>();
        await using var reader = await cmd.ExecuteReaderAsync(cancellationToken);
        while (await reader.ReadAsync(cancellationToken))
        {
            list.Add(ReadDocument(reader));
        }

        return list;
    }

    public async Task<bool> DeleteDocumentAsync(
        string documentId,
        string? tenantId = null,
        CancellationToken cancellationToken = default)
    {
        await InitializeAsync(cancellationToken);

        await using var conn = await _dataSource.OpenConnectionAsync(cancellationToken);
        var sql = string.IsNullOrWhiteSpace(tenantId)
            ? $"DELETE FROM {_docsTable} WHERE id = @id"
            : $"DELETE FROM {_docsTable} WHERE id = @id AND tenant_id = @tenant";

        await using var cmd = new NpgsqlCommand(sql, conn);
        cmd.Parameters.AddWithValue("id", documentId);
        if (!string.IsNullOrWhiteSpace(tenantId))
        {
            cmd.Parameters.AddWithValue("tenant", tenantId);
        }

        return await cmd.ExecuteNonQueryAsync(cancellationToken) > 0;
    }

    public async Task<bool> HealthCheckAsync(CancellationToken cancellationToken = default)
    {
        try
        {
            await using var conn = await _dataSource.OpenConnectionAsync(cancellationToken);
            await using var cmd = new NpgsqlCommand("SELECT 1", conn);
            await cmd.ExecuteScalarAsync(cancellationToken);
            return true;
        }
        catch (Exception ex)
        {
            _logger.LogWarning(ex, "PgVector health check failed.");
            return false;
        }
    }

    private static (string WhereSql, List<NpgsqlParameter> Parameters) BuildWhereClause(SearchOptions options)
    {
        var clauses = new List<string>();
        var parameters = new List<NpgsqlParameter>();

        if (!string.IsNullOrWhiteSpace(options.TenantId))
        {
            clauses.Add("tenant_id = @tenant");
            parameters.Add(new NpgsqlParameter("tenant", options.TenantId));
        }

        if (options.MetadataFilters is { Count: > 0 })
        {
            clauses.Add("metadata @> @meta_filter");
            parameters.Add(new NpgsqlParameter("meta_filter", NpgsqlDbType.Jsonb)
            {
                Value = JsonSerializer.Serialize(options.MetadataFilters)
            });
        }

        return clauses.Count == 0
            ? (string.Empty, parameters)
            : ($"WHERE {string.Join(" AND ", clauses)}", parameters);
    }

    private static TextChunk ReadChunk(NpgsqlDataReader reader)
    {
        var metaJson = reader.GetString(11);
        var meta = JsonSerializer.Deserialize<Dictionary<string, string>>(metaJson) ?? new Dictionary<string, string>();
        return new TextChunk
        {
            Id = reader.GetString(0),
            DocumentId = reader.GetString(1),
            TenantId = reader.GetString(2),
            DocumentTitle = reader.GetString(3),
            Source = reader.GetString(4),
            ChunkIndex = reader.GetInt32(5),
            PageNumber = reader.IsDBNull(6) ? null : reader.GetInt32(6),
            HeadingPath = reader.IsDBNull(7) ? null : reader.GetString(7),
            Content = reader.GetString(8),
            EstimatedTokens = reader.GetInt32(9),
            CreatedAt = reader.GetFieldValue<DateTimeOffset>(10),
            Metadata = meta
        };
    }

    private static DocumentRecord ReadDocument(NpgsqlDataReader reader)
    {
        var metaJson = reader.GetString(9);
        var meta = JsonSerializer.Deserialize<Dictionary<string, string>>(metaJson) ?? new Dictionary<string, string>();
        return new DocumentRecord
        {
            Id = reader.GetString(0),
            TenantId = reader.GetString(1),
            Title = reader.GetString(2),
            Source = reader.GetString(3),
            ContentType = reader.GetString(4),
            ContentHash = reader.GetString(5),
            ChunkCount = reader.GetInt32(6),
            SizeBytes = reader.GetInt64(7),
            IngestedAt = reader.GetFieldValue<DateTimeOffset>(8),
            Metadata = meta
        };
    }

    public ValueTask DisposeAsync() => _dataSource.DisposeAsync();

    [GeneratedRegex(@"^[a-zA-Z0-9_]+$")]
    private static partial Regex SafeIdentifierRegex();
}
