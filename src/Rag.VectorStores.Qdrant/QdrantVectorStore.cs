using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using Qdrant.Client;
using Qdrant.Client.Grpc;
using Rag.Core.Abstractions;
using Rag.Core.Models;
using Rag.Core.Retrieval;

namespace Rag.VectorStores.Qdrant;

/// <summary>
/// Production Qdrant vector store adapter using Qdrant.Client gRPC SDK.
/// Uses a single collection with payload indexes for tenant_id and document_id.
/// </summary>
public sealed class QdrantVectorStore : IVectorStore
{
    private readonly QdrantClient _client;
    private readonly QdrantOptions _options;
    private readonly ILogger<QdrantVectorStore> _logger;
    private readonly SemaphoreSlim _initLock = new(1, 1);
    private bool _initialized;

    public string ProviderName => "Qdrant";

    public QdrantVectorStore(
        QdrantClient client,
        IOptions<QdrantOptions> options,
        ILogger<QdrantVectorStore> logger)
    {
        _client = client;
        _options = options.Value;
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

            var exists = await _client.CollectionExistsAsync(_options.CollectionName, cancellationToken);
            if (!exists)
            {
                await _client.CreateCollectionAsync(
                    _options.CollectionName,
                    new VectorParams
                    {
                        Size = (ulong)_options.VectorDimensions,
                        Distance = Distance.Cosine
                    },
                    cancellationToken: cancellationToken);

                await _client.CreatePayloadIndexAsync(_options.CollectionName, "tenant_id", PayloadSchemaType.Keyword, cancellationToken: cancellationToken);
                await _client.CreatePayloadIndexAsync(_options.CollectionName, "document_id", PayloadSchemaType.Keyword, cancellationToken: cancellationToken);
                await _client.CreatePayloadIndexAsync(_options.CollectionName, "content", PayloadSchemaType.Text, cancellationToken: cancellationToken);

                _logger.LogInformation("Created Qdrant collection {Collection} ({Dimensions} dims, Cosine)",
                    _options.CollectionName, _options.VectorDimensions);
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

        // Remove stale chunks for the same document/tenant before upserting new ones.
        await DeleteDocumentAsync(document.Id, document.TenantId, cancellationToken);

        var points = records.Select(rec =>
        {
            var chunk = rec.Chunk;
            var point = new PointStruct
            {
                Id = DeterministicUuid(chunk.Id),
                Vectors = rec.Embedding.ToArray(),
                Payload =
                {
                    ["chunk_id"] = chunk.Id,
                    ["document_id"] = document.Id,
                    ["document_title"] = document.Title,
                    ["source"] = document.Source,
                    ["content_type"] = document.ContentType,
                    ["tenant_id"] = document.TenantId,
                    ["chunk_index"] = chunk.ChunkIndex,
                    ["content"] = chunk.Content,
                    ["estimated_tokens"] = chunk.EstimatedTokens,
                    ["created_at"] = chunk.CreatedAt.ToString("O"),
                    ["metadata_json"] = JsonSerializer.Serialize(chunk.Metadata),
                    ["doc_content_hash"] = document.ContentHash,
                    ["doc_chunk_count"] = document.ChunkCount,
                    ["doc_size_bytes"] = document.SizeBytes,
                    ["doc_ingested_at"] = document.IngestedAt.ToString("O"),
                    ["doc_metadata_json"] = JsonSerializer.Serialize(document.Metadata)
                }
            };

            if (chunk.PageNumber.HasValue)
            {
                point.Payload["page_number"] = chunk.PageNumber.Value;
            }

            if (!string.IsNullOrWhiteSpace(chunk.HeadingPath))
            {
                point.Payload["heading_path"] = chunk.HeadingPath;
            }

            foreach (var (k, v) in chunk.Metadata)
            {
                point.Payload[$"meta_{k}"] = v;
            }

            return point;
        }).ToList();

        await _client.UpsertAsync(_options.CollectionName, points, cancellationToken: cancellationToken);
    }

    public async Task<IReadOnlyList<SearchResult>> SearchVectorAsync(
        ReadOnlyMemory<float> queryEmbedding,
        SearchOptions options,
        int limit,
        CancellationToken cancellationToken = default)
    {
        await InitializeAsync(cancellationToken);

        var filter = BuildFilter(options);
        var hits = await _client.QueryAsync(
            new QueryPoints
            {
                CollectionName = _options.CollectionName,
                Query = queryEmbedding.ToArray(),
                Filter = filter,
                Limit = (ulong)Math.Max(1, limit),
                WithPayload = true,
                WithVectors = true
            },
            cancellationToken: cancellationToken);

        return hits.Select(hit => new SearchResult
        {
            Chunk = MapChunk(hit.Payload),
            Score = hit.Score,
            VectorScore = hit.Score,
            Mode = RetrievalMode.Vector,
            Embedding = ExtractVector(hit.Vectors)
        }).ToList();
    }

    public async Task<IReadOnlyList<SearchResult>> SearchKeywordAsync(
        string queryText,
        SearchOptions options,
        int limit,
        CancellationToken cancellationToken = default)
    {
        await InitializeAsync(cancellationToken);

        var terms = LexicalScorer.Tokenize(queryText);
        if (terms.Count == 0)
        {
            return [];
        }

        var filter = BuildFilter(options) ?? new Filter();
        foreach (var term in terms.Take(8))
        {
            filter.Should.Add(new Condition
            {
                Field = new FieldCondition
                {
                    Key = "content",
                    Match = new Match { Text = term }
                }
            });
        }

        var scroll = await _client.ScrollAsync(
            _options.CollectionName,
            filter: filter,
            limit: (uint)Math.Max(limit * 2, 20),
            payloadSelector: true,
            vectorsSelector: true,
            cancellationToken: cancellationToken);

        return scroll.Result
            .Select(point =>
            {
                var chunk = MapChunk(point.Payload);
                var score = LexicalScorer.Score(terms, $"{chunk.DocumentTitle} {chunk.HeadingPath} {chunk.Content}");
                return new SearchResult
                {
                    Chunk = chunk,
                    Score = score,
                    KeywordScore = score,
                    Mode = RetrievalMode.Keyword,
                    Embedding = ExtractVector(point.Vectors)
                };
            })
            .Where(r => r.Score > 0)
            .OrderByDescending(r => r.Score)
            .Take(limit)
            .ToList();
    }

    public async Task<DocumentRecord?> GetDocumentAsync(
        string documentId,
        string? tenantId = null,
        CancellationToken cancellationToken = default)
    {
        await InitializeAsync(cancellationToken);

        var filter = new Filter
        {
            Must =
            {
                new Condition
                {
                    Field = new FieldCondition { Key = "document_id", Match = new Match { Keyword = documentId } }
                }
            }
        };

        if (!string.IsNullOrWhiteSpace(tenantId))
        {
            filter.Must.Add(new Condition
            {
                Field = new FieldCondition { Key = "tenant_id", Match = new Match { Keyword = tenantId } }
            });
        }

        var scroll = await _client.ScrollAsync(
            _options.CollectionName,
            filter: filter,
            limit: 1,
            payloadSelector: true,
            cancellationToken: cancellationToken);

        return scroll.Result.Count == 0 ? null : MapDocument(scroll.Result[0].Payload);
    }

    public async Task<IReadOnlyList<DocumentRecord>> ListDocumentsAsync(
        string? tenantId = null,
        CancellationToken cancellationToken = default)
    {
        await InitializeAsync(cancellationToken);

        Filter? filter = null;
        if (!string.IsNullOrWhiteSpace(tenantId))
        {
            filter = new Filter
            {
                Must =
                {
                    new Condition
                    {
                        Field = new FieldCondition { Key = "tenant_id", Match = new Match { Keyword = tenantId } }
                    }
                }
            };
        }

        var docs = new Dictionary<string, DocumentRecord>(StringComparer.Ordinal);
        PointId? offset = null;

        do
        {
            var page = await _client.ScrollAsync(
                _options.CollectionName,
                filter: filter,
                limit: 256,
                offset: offset,
                payloadSelector: true,
                cancellationToken: cancellationToken);

            foreach (var point in page.Result)
            {
                var docId = GetString(point.Payload, "document_id");
                if (!string.IsNullOrEmpty(docId) && !docs.ContainsKey(docId))
                {
                    docs[docId] = MapDocument(point.Payload);
                }
            }

            offset = page.NextPageOffset;
        } while (offset is not null);

        return docs.Values.OrderByDescending(d => d.IngestedAt).ToList();
    }

    public async Task<bool> DeleteDocumentAsync(
        string documentId,
        string? tenantId = null,
        CancellationToken cancellationToken = default)
    {
        await InitializeAsync(cancellationToken);

        var filter = new Filter
        {
            Must =
            {
                new Condition
                {
                    Field = new FieldCondition { Key = "document_id", Match = new Match { Keyword = documentId } }
                }
            }
        };

        if (!string.IsNullOrWhiteSpace(tenantId))
        {
            filter.Must.Add(new Condition
            {
                Field = new FieldCondition { Key = "tenant_id", Match = new Match { Keyword = tenantId } }
            });
        }

        await _client.DeleteAsync(_options.CollectionName, filter, cancellationToken: cancellationToken);
        return true;
    }

    public async Task<bool> HealthCheckAsync(CancellationToken cancellationToken = default)
    {
        try
        {
            await _client.ListCollectionsAsync(cancellationToken);
            return true;
        }
        catch (Exception ex)
        {
            _logger.LogWarning(ex, "Qdrant health check failed.");
            return false;
        }
    }

    private static Filter? BuildFilter(SearchOptions options)
    {
        var conditions = new List<Condition>();
        if (!string.IsNullOrWhiteSpace(options.TenantId))
        {
            conditions.Add(new Condition
            {
                Field = new FieldCondition { Key = "tenant_id", Match = new Match { Keyword = options.TenantId } }
            });
        }

        if (options.MetadataFilters is { Count: > 0 })
        {
            foreach (var (key, value) in options.MetadataFilters)
            {
                conditions.Add(new Condition
                {
                    Field = new FieldCondition { Key = $"meta_{key}", Match = new Match { Keyword = value } }
                });
            }
        }

        if (conditions.Count == 0)
        {
            return null;
        }

        var filter = new Filter();
        filter.Must.AddRange(conditions);
        return filter;
    }

    private static TextChunk MapChunk(IDictionary<string, Value> payload)
    {
        var metaJson = GetString(payload, "metadata_json");
        var meta = string.IsNullOrWhiteSpace(metaJson)
            ? new Dictionary<string, string>()
            : JsonSerializer.Deserialize<Dictionary<string, string>>(metaJson) ?? new Dictionary<string, string>();

        return new TextChunk
        {
            Id = GetString(payload, "chunk_id"),
            DocumentId = GetString(payload, "document_id"),
            DocumentTitle = GetString(payload, "document_title"),
            Source = GetString(payload, "source"),
            TenantId = GetString(payload, "tenant_id", "default"),
            ChunkIndex = (int)GetLong(payload, "chunk_index"),
            PageNumber = payload.TryGetValue("page_number", out var page) ? (int)page.IntegerValue : null,
            HeadingPath = payload.TryGetValue("heading_path", out var heading) ? heading.StringValue : null,
            Content = GetString(payload, "content"),
            EstimatedTokens = (int)GetLong(payload, "estimated_tokens"),
            CreatedAt = DateTimeOffset.TryParse(GetString(payload, "created_at"), out var dt) ? dt : DateTimeOffset.UtcNow,
            Metadata = meta
        };
    }

    private static DocumentRecord MapDocument(IDictionary<string, Value> payload)
    {
        var metaJson = GetString(payload, "doc_metadata_json");
        var meta = string.IsNullOrWhiteSpace(metaJson)
            ? new Dictionary<string, string>()
            : JsonSerializer.Deserialize<Dictionary<string, string>>(metaJson) ?? new Dictionary<string, string>();

        return new DocumentRecord
        {
            Id = GetString(payload, "document_id"),
            Title = GetString(payload, "document_title"),
            Source = GetString(payload, "source"),
            ContentType = GetString(payload, "content_type", "text/plain"),
            TenantId = GetString(payload, "tenant_id", "default"),
            ContentHash = GetString(payload, "doc_content_hash"),
            ChunkCount = (int)GetLong(payload, "doc_chunk_count"),
            SizeBytes = GetLong(payload, "doc_size_bytes"),
            IngestedAt = DateTimeOffset.TryParse(GetString(payload, "doc_ingested_at"), out var dt) ? dt : DateTimeOffset.UtcNow,
            Metadata = meta
        };
    }

    private static string GetString(IDictionary<string, Value> payload, string key, string fallback = "") =>
        payload.TryGetValue(key, out var val) && val.KindCase == Value.KindOneofCase.StringValue
            ? val.StringValue
            : fallback;

    private static long GetLong(IDictionary<string, Value> payload, string key) =>
        payload.TryGetValue(key, out var val) && val.KindCase == Value.KindOneofCase.IntegerValue
            ? val.IntegerValue
            : 0;

    private static ReadOnlyMemory<float>? ExtractVector(VectorsOutput? vectors)
    {
        var data = vectors?.Vector?.Dense?.Data;
        return data is { Count: > 0 } ? data.ToArray() : null;
    }

    private static Guid DeterministicUuid(string input)
    {
        var hash = SHA256.HashData(Encoding.UTF8.GetBytes(input));
        Span<byte> bytes = stackalloc byte[16];
        hash.AsSpan(0, 16).CopyTo(bytes);
        return new Guid(bytes);
    }
}
