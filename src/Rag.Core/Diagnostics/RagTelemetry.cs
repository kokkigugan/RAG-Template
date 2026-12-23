using System.Diagnostics;
using System.Diagnostics.Metrics;

namespace Rag.Core.Diagnostics;

/// <summary>
/// Central OpenTelemetry-compatible ActivitySource and Meter for RAG operations.
/// Wire these names into AddOpenTelemetry() in your host application for tracing &amp; metrics.
/// </summary>
public static class RagTelemetry
{
    public const string ActivitySourceName = "Rag.Core";
    public const string MeterName = "Rag.Core";

    public static readonly ActivitySource ActivitySource = new(ActivitySourceName, "1.0.0");
    public static readonly Meter Meter = new(MeterName, "1.0.0");

    public static readonly Counter<long> IngestedDocuments =
        Meter.CreateCounter<long>("rag.documents.ingested", description: "Number of ingested documents");

    public static readonly Counter<long> IngestedChunks =
        Meter.CreateCounter<long>("rag.chunks.ingested", description: "Number of embedded and stored chunks");

    public static readonly Counter<long> QueriesExecuted =
        Meter.CreateCounter<long>("rag.queries.executed", description: "Number of RAG queries executed");

    public static readonly Histogram<double> RetrievalDurationMs =
        Meter.CreateHistogram<double>("rag.retrieval.duration_ms", unit: "ms", description: "Retrieval latency in milliseconds");

    public static readonly Histogram<double> GenerationDurationMs =
        Meter.CreateHistogram<double>("rag.generation.duration_ms", unit: "ms", description: "LLM generation latency in milliseconds");

    public static readonly Histogram<int> RetrievedChunkCount =
        Meter.CreateHistogram<int>("rag.retrieval.chunk_count", description: "Number of chunks retrieved per query");
}
