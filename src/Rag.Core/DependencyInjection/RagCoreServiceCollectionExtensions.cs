using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Rag.Core.Abstractions;
using Rag.Core.Chunking;
using Rag.Core.Options;
using Rag.Core.Parsing;
using Rag.Core.Pipeline;
using Rag.Core.Retrieval;

namespace Rag.Core.DependencyInjection;

public static class RagCoreServiceCollectionExtensions
{
    /// <summary>
    /// Registers the core RAG pipeline, built-in document parsers, chunker, MMR reranker,
    /// and query rewriter. Pair this with an AI provider (e.g., AddRagOllama or AddRagOpenAi) and a vector
    /// store (e.g., AddInMemoryVectorStore, AddQdrantVectorStore, or AddPgVectorStore).
    /// </summary>
    public static IServiceCollection AddRagCore(
        this IServiceCollection services,
        IConfiguration? configuration = null,
        Action<RagOptions>? configure = null)
    {
        if (configuration is not null)
        {
            services.Configure<RagOptions>(configuration.GetSection(RagOptions.SectionName));
        }

        if (configure is not null)
        {
            services.Configure(configure);
        }
        else if (configuration is null)
        {
            services.AddOptions<RagOptions>();
        }

        services.TryAddSingleton<ITextChunker, RecursiveCharacterChunker>();
        services.TryAddSingleton<IReranker, MmrReranker>();

        services.AddSingleton<IDocumentParser, PlainTextDocumentParser>();
        services.AddSingleton<IDocumentParser, HtmlDocumentParser>();
        services.AddSingleton<IDocumentParser, PdfDocumentParser>();
        services.AddSingleton<IDocumentParser, DocxDocumentParser>();

        services.TryAddScoped<IQueryRewriter, LlmQueryRewriter>();
        services.TryAddScoped<IRagPipeline, DefaultRagPipeline>();

        return services;
    }
}
