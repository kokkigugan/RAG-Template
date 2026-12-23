using System.Diagnostics;
using System.Runtime.CompilerServices;
using System.Security.Cryptography;
using System.Text;
using Microsoft.Extensions.AI;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using Rag.Core.Abstractions;
using Rag.Core.Diagnostics;
using Rag.Core.Models;
using Rag.Core.Options;
using Rag.Core.Prompting;
using Rag.Core.Retrieval;

namespace Rag.Core.Pipeline;

public sealed class DefaultRagPipeline : IRagPipeline
{
    private readonly IVectorStore _vectorStore;
    private readonly IEmbeddingGenerator<string, Embedding<float>> _embeddingGenerator;
    private readonly IChatClient _chatClient;
    private readonly ITextChunker _chunker;
    private readonly IEnumerable<IDocumentParser> _parsers;
    private readonly IReranker _reranker;
    private readonly IQueryRewriter _queryRewriter;
    private readonly RagOptions _options;
    private readonly DefaultPromptBuilder _promptBuilder;
    private readonly ILogger<DefaultRagPipeline> _logger;

    public DefaultRagPipeline(
        IVectorStore vectorStore,
        IEmbeddingGenerator<string, Embedding<float>> embeddingGenerator,
        IChatClient chatClient,
        ITextChunker chunker,
        IEnumerable<IDocumentParser> parsers,
        IReranker reranker,
        IQueryRewriter queryRewriter,
        IOptions<RagOptions> options,
        ILogger<DefaultRagPipeline> logger)
    {
        _vectorStore = vectorStore;
        _embeddingGenerator = embeddingGenerator;
        _chatClient = chatClient;
        _chunker = chunker;
        _parsers = parsers;
        _reranker = reranker;
        _queryRewriter = queryRewriter;
        _options = options.Value;
        _promptBuilder = new DefaultPromptBuilder(_options);
        _logger = logger;
    }

    public async Task<IngestionResult> IngestTextAsync(
        IngestTextRequest request,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(request);
        if (string.IsNullOrWhiteSpace(request.Content))
        {
            throw new ArgumentException("Document content cannot be empty.", nameof(request));
        }

        var parsed = new ParsedDocument
        {
            Title = string.IsNullOrWhiteSpace(request.Title) ? "Untitled Document" : request.Title.Trim(),
            Source = string.IsNullOrWhiteSpace(request.Source) ? $"{request.Title}.txt" : request.Source.Trim(),
            ContentType = string.IsNullOrWhiteSpace(request.ContentType) ? "text/plain" : request.ContentType,
            Sections = [new ParsedSection(request.Content.Replace("\r\n", "\n", StringComparison.Ordinal))],
            Metadata = request.Metadata ?? new Dictionary<string, string>()
        };

        var sizeBytes = Encoding.UTF8.GetByteCount(request.Content);
        return await IngestParsedAsync(
            parsed,
            request.DocumentId,
            request.TenantId,
            sizeBytes,
            request.SkipIfUnchanged,
            cancellationToken);
    }

    public async Task<IngestionResult> IngestFileAsync(
        Stream stream,
        string fileName,
        string? contentType = null,
        string? title = null,
        string tenantId = "default",
        IReadOnlyDictionary<string, string>? metadata = null,
        bool skipIfUnchanged = true,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(stream);
        if (string.IsNullOrWhiteSpace(fileName))
        {
            throw new ArgumentException("File name is required.", nameof(fileName));
        }

        var parser = _parsers.FirstOrDefault(p => p.CanParse(fileName, contentType))
            ?? throw new NotSupportedException($"No document parser registered for '{fileName}' ({contentType ?? "unknown content type"}).");

        using var buffer = new MemoryStream();
        await stream.CopyToAsync(buffer, cancellationToken);
        if (buffer.Length > _options.MaxUploadSizeBytes)
        {
            throw new InvalidOperationException($"File exceeds maximum allowed size of {_options.MaxUploadSizeBytes} bytes.");
        }

        buffer.Position = 0;
        var parsed = await parser.ParseAsync(buffer, fileName, contentType, cancellationToken);

        var mergedMeta = new Dictionary<string, string>(parsed.Metadata, StringComparer.OrdinalIgnoreCase);
        if (metadata is not null)
        {
            foreach (var (k, v) in metadata)
            {
                mergedMeta[k] = v;
            }
        }

        var enriched = parsed with
        {
            Title = !string.IsNullOrWhiteSpace(title) ? title.Trim() : parsed.Title,
            Metadata = mergedMeta
        };

        return await IngestParsedAsync(
            enriched,
            documentId: null,
            tenantId,
            buffer.Length,
            skipIfUnchanged,
            cancellationToken);
    }

    private async Task<IngestionResult> IngestParsedAsync(
        ParsedDocument parsed,
        string? documentId,
        string tenantId,
        long sizeBytes,
        bool skipIfUnchanged,
        CancellationToken cancellationToken)
    {
        using var activity = RagTelemetry.ActivitySource.StartActivity("rag.ingest");
        var sw = Stopwatch.StartNew();

        await _vectorStore.InitializeAsync(cancellationToken);

        var resolvedTenant = string.IsNullOrWhiteSpace(tenantId) ? "default" : tenantId.Trim();
        var contentHash = ComputeSha256(parsed.FullText);
        var resolvedId = !string.IsNullOrWhiteSpace(documentId)
            ? documentId.Trim()
            : GenerateDeterministicId(resolvedTenant, parsed.Source);

        activity?.SetTag("rag.document_id", resolvedId);
        activity?.SetTag("rag.tenant_id", resolvedTenant);
        activity?.SetTag("rag.source", parsed.Source);

        if (skipIfUnchanged)
        {
            var existing = await _vectorStore.GetDocumentAsync(resolvedId, resolvedTenant, cancellationToken);
            if (existing is not null && string.Equals(existing.ContentHash, contentHash, StringComparison.OrdinalIgnoreCase))
            {
                _logger.LogInformation("Skipping unchanged document {DocumentId} ({Source})", resolvedId, parsed.Source);
                return new IngestionResult
                {
                    Document = existing,
                    SkippedAsDuplicate = true,
                    DurationMs = sw.Elapsed.TotalMilliseconds
                };
            }
        }

        var chunks = _chunker.Chunk(parsed, resolvedId, resolvedTenant);
        if (chunks.Count == 0)
        {
            throw new InvalidOperationException($"Document '{parsed.Source}' produced no extractable text chunks.");
        }

        // Batch embedding calls to respect provider token/rate limits.
        var batchSize = Math.Max(1, _options.EmbeddingBatchSize);
        var records = new List<VectorRecord>(chunks.Count);

        for (var offset = 0; offset < chunks.Count; offset += batchSize)
        {
            var batch = chunks.Skip(offset).Take(batchSize).ToList();
            var inputs = batch.Select(BuildEmbeddingInput).ToList();
            var embeddings = await _embeddingGenerator.GenerateAsync(inputs, cancellationToken: cancellationToken);

            for (var i = 0; i < batch.Count; i++)
            {
                records.Add(new VectorRecord
                {
                    Chunk = batch[i],
                    Embedding = embeddings[i].Vector,
                    ContentHash = ComputeSha256(batch[i].Content)
                });
            }
        }

        var docRecord = new DocumentRecord
        {
            Id = resolvedId,
            Title = parsed.Title,
            Source = parsed.Source,
            ContentType = parsed.ContentType,
            TenantId = resolvedTenant,
            ContentHash = contentHash,
            ChunkCount = records.Count,
            SizeBytes = sizeBytes,
            IngestedAt = DateTimeOffset.UtcNow,
            Metadata = parsed.Metadata
        };

        await _vectorStore.UpsertAsync(docRecord, records, cancellationToken);

        RagTelemetry.IngestedDocuments.Add(1, new KeyValuePair<string, object?>("tenant", resolvedTenant));
        RagTelemetry.IngestedChunks.Add(records.Count, new KeyValuePair<string, object?>("tenant", resolvedTenant));

        sw.Stop();
        _logger.LogInformation(
            "Ingested document {DocumentId} ({Title}) with {ChunkCount} chunks in {ElapsedMs:F1}ms",
            resolvedId, docRecord.Title, records.Count, sw.Elapsed.TotalMilliseconds);

        return new IngestionResult
        {
            Document = docRecord,
            SkippedAsDuplicate = false,
            DurationMs = sw.Elapsed.TotalMilliseconds
        };
    }

    public async Task<IReadOnlyList<SearchResult>> RetrieveAsync(
        string query,
        SearchOptions? options = null,
        CancellationToken cancellationToken = default)
    {
        var (results, _) = await RetrieveInternalAsync(query, options, cancellationToken);
        return results;
    }

    private async Task<(IReadOnlyList<SearchResult> Results, double RetrievalMs)> RetrieveInternalAsync(
        string query,
        SearchOptions? options,
        CancellationToken cancellationToken)
    {
        using var activity = RagTelemetry.ActivitySource.StartActivity("rag.retrieve");
        var sw = Stopwatch.StartNew();

        await _vectorStore.InitializeAsync(cancellationToken);

        var opts = options ?? new SearchOptions
        {
            TopK = _options.Retrieval.DefaultTopK,
            MinScore = _options.Retrieval.DefaultMinScore,
            UseHybridSearch = _options.Retrieval.DefaultUseHybridSearch,
            UseMmrReranking = _options.Retrieval.DefaultUseMmrReranking,
            MmrLambda = _options.Retrieval.DefaultMmrLambda,
            CandidateMultiplier = _options.Retrieval.CandidateMultiplier
        };

        var topK = Math.Clamp(opts.TopK, 1, 50);
        var candidateLimit = Math.Max(topK, topK * Math.Max(1, opts.CandidateMultiplier));

        var queryEmbeddingResult = await _embeddingGenerator.GenerateAsync([query], cancellationToken: cancellationToken);
        var queryVector = queryEmbeddingResult[0].Vector;

        var vectorResults = await _vectorStore.SearchVectorAsync(queryVector, opts, candidateLimit, cancellationToken);

        IReadOnlyList<SearchResult> combined;
        if (opts.UseHybridSearch)
        {
            var keywordResults = await _vectorStore.SearchKeywordAsync(query, opts, candidateLimit, cancellationToken);
            combined = ReciprocalRankFusion.Fuse(vectorResults, keywordResults, _options.Retrieval.RrfK);
        }
        else
        {
            combined = vectorResults.Select(r => r with { VectorScore = r.Score, Mode = RetrievalMode.Vector }).ToList();
        }

        if (opts.MinScore > 0)
        {
            combined = combined.Where(r => r.Score >= opts.MinScore).ToList();
        }

        var finalResults = opts.UseMmrReranking
            ? _reranker.Rerank(combined, queryVector, topK, opts.MmrLambda)
            : combined.Take(topK).ToList();

        sw.Stop();
        RagTelemetry.RetrievalDurationMs.Record(sw.Elapsed.TotalMilliseconds);
        RagTelemetry.RetrievedChunkCount.Record(finalResults.Count);
        activity?.SetTag("rag.retrieval.count", finalResults.Count);
        activity?.SetTag("rag.retrieval.hybrid", opts.UseHybridSearch);
        activity?.SetTag("rag.retrieval.mmr", opts.UseMmrReranking);

        return (finalResults, sw.Elapsed.TotalMilliseconds);
    }

    public async Task<RagResponse> QueryAsync(
        RagQuery query,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(query);
        if (string.IsNullOrWhiteSpace(query.Question))
        {
            throw new ArgumentException("Question cannot be empty.", nameof(query));
        }

        using var activity = RagTelemetry.ActivitySource.StartActivity("rag.query");
        var totalSw = Stopwatch.StartNew();

        var effectiveQuery = _options.EnableQueryRewriting
            ? await _queryRewriter.RewriteAsync(query.Question, query.History, cancellationToken)
            : query.Question;

        var (chunks, retrievalMs) = await RetrieveInternalAsync(effectiveQuery, query.Search, cancellationToken);
        var (messages, citations, contextTokens) = _promptBuilder.Build(query, chunks);

        var genSw = Stopwatch.StartNew();
        var chatOptions = new ChatOptions
        {
            Temperature = query.Temperature ?? _options.Prompting.DefaultTemperature,
            MaxOutputTokens = query.MaxOutputTokens ?? _options.Prompting.DefaultMaxOutputTokens
        };

        var completion = await _chatClient.GetResponseAsync(messages, chatOptions, cancellationToken);
        genSw.Stop();
        totalSw.Stop();

        RagTelemetry.QueriesExecuted.Add(1);
        RagTelemetry.GenerationDurationMs.Record(genSw.Elapsed.TotalMilliseconds);

        return new RagResponse
        {
            Answer = completion.Text ?? string.Empty,
            Citations = citations,
            RetrievedChunks = chunks,
            EffectiveQuery = effectiveQuery,
            Metrics = new RagMetrics
            {
                RetrievalMs = retrievalMs,
                GenerationMs = genSw.Elapsed.TotalMilliseconds,
                TotalMs = totalSw.Elapsed.TotalMilliseconds,
                RetrievedChunkCount = chunks.Count,
                ContextTokensEstimate = contextTokens,
                InputTokens = (int?)completion.Usage?.InputTokenCount,
                OutputTokens = (int?)completion.Usage?.OutputTokenCount,
                Model = completion.ModelId
            }
        };
    }

    public async IAsyncEnumerable<RagStreamEvent> QueryStreamAsync(
        RagQuery query,
        [EnumeratorCancellation] CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(query);
        if (string.IsNullOrWhiteSpace(query.Question))
        {
            yield return RagStreamEvent.ErrorEvent("Question cannot be empty.");
            yield break;
        }

        using var activity = RagTelemetry.ActivitySource.StartActivity("rag.query.stream");
        var totalSw = Stopwatch.StartNew();

        var effectiveQuery = _options.EnableQueryRewriting
            ? await _queryRewriter.RewriteAsync(query.Question, query.History, cancellationToken)
            : query.Question;

        var (chunks, retrievalMs) = await RetrieveInternalAsync(effectiveQuery, query.Search, cancellationToken);
        var (messages, citations, contextTokens) = _promptBuilder.Build(query, chunks);

        // Emit citations before first token so UI can render sources immediately.
        yield return RagStreamEvent.CitationsEvent(citations, effectiveQuery);

        var genSw = Stopwatch.StartNew();
        var chatOptions = new ChatOptions
        {
            Temperature = query.Temperature ?? _options.Prompting.DefaultTemperature,
            MaxOutputTokens = query.MaxOutputTokens ?? _options.Prompting.DefaultMaxOutputTokens
        };

        string? modelId = null;
        int? inputTokens = null;
        int? outputTokens = null;

        await foreach (var update in _chatClient.GetStreamingResponseAsync(messages, chatOptions, cancellationToken))
        {
            if (update.ModelId is not null)
            {
                modelId = update.ModelId;
            }

            if (!string.IsNullOrEmpty(update.Text))
            {
                yield return RagStreamEvent.DeltaEvent(update.Text);
            }

            foreach (var content in update.Contents.OfType<UsageContent>())
            {
                inputTokens = (int?)content.Details.InputTokenCount;
                outputTokens = (int?)content.Details.OutputTokenCount;
            }
        }

        genSw.Stop();
        totalSw.Stop();

        RagTelemetry.QueriesExecuted.Add(1);
        RagTelemetry.GenerationDurationMs.Record(genSw.Elapsed.TotalMilliseconds);

        yield return RagStreamEvent.CompletedEvent(new RagMetrics
        {
            RetrievalMs = retrievalMs,
            GenerationMs = genSw.Elapsed.TotalMilliseconds,
            TotalMs = totalSw.Elapsed.TotalMilliseconds,
            RetrievedChunkCount = chunks.Count,
            ContextTokensEstimate = contextTokens,
            InputTokens = inputTokens,
            OutputTokens = outputTokens,
            Model = modelId
        });
    }

    private static string BuildEmbeddingInput(TextChunk chunk)
    {
        var prefix = new StringBuilder();
        prefix.Append("Document: ").Append(chunk.DocumentTitle);
        if (!string.IsNullOrWhiteSpace(chunk.HeadingPath))
        {
            prefix.Append(" | Section: ").Append(chunk.HeadingPath);
        }
        prefix.Append("\n\n").Append(chunk.Content);
        return prefix.ToString();
    }

    private static string ComputeSha256(string input)
    {
        var bytes = SHA256.HashData(Encoding.UTF8.GetBytes(input));
        return Convert.ToHexStringLower(bytes);
    }

    private static string GenerateDeterministicId(string tenantId, string source)
    {
        var hash = ComputeSha256($"{tenantId}::{source.ToLowerInvariant()}");
        return $"doc_{hash[..16]}";
    }
}
