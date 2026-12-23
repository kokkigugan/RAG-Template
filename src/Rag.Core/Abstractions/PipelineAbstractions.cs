using Rag.Core.Models;

namespace Rag.Core.Abstractions;

public interface IDocumentParser
{
    bool CanParse(string fileName, string? contentType);

    Task<ParsedDocument> ParseAsync(
        Stream stream,
        string fileName,
        string? contentType = null,
        CancellationToken cancellationToken = default);
}

public interface ITextChunker
{
    IReadOnlyList<TextChunk> Chunk(ParsedDocument document, string documentId, string tenantId = "default");
}

public interface IReranker
{
    IReadOnlyList<SearchResult> Rerank(
        IReadOnlyList<SearchResult> candidates,
        ReadOnlyMemory<float> queryEmbedding,
        int topK,
        double lambda = 0.7);
}

public interface IQueryRewriter
{
    Task<string> RewriteAsync(
        string question,
        IReadOnlyList<ConversationTurn>? history,
        CancellationToken cancellationToken = default);
}

public interface IRagPipeline
{
    Task<IngestionResult> IngestTextAsync(
        IngestTextRequest request,
        CancellationToken cancellationToken = default);

    Task<IngestionResult> IngestFileAsync(
        Stream stream,
        string fileName,
        string? contentType = null,
        string? title = null,
        string tenantId = "default",
        IReadOnlyDictionary<string, string>? metadata = null,
        bool skipIfUnchanged = true,
        CancellationToken cancellationToken = default);

    Task<IReadOnlyList<SearchResult>> RetrieveAsync(
        string query,
        SearchOptions? options = null,
        CancellationToken cancellationToken = default);

    Task<RagResponse> QueryAsync(
        RagQuery query,
        CancellationToken cancellationToken = default);

    IAsyncEnumerable<RagStreamEvent> QueryStreamAsync(
        RagQuery query,
        CancellationToken cancellationToken = default);
}
