using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Options;
using Qdrant.Client;
using Rag.Core.Abstractions;

namespace Rag.VectorStores.Qdrant;

public static class QdrantServiceCollectionExtensions
{
    public static IServiceCollection AddQdrantVectorStore(
        this IServiceCollection services,
        IConfiguration configuration,
        Action<QdrantOptions>? configure = null)
    {
        services.Configure<QdrantOptions>(configuration.GetSection(QdrantOptions.SectionName));
        if (configure is not null)
        {
            services.Configure(configure);
        }

        services.TryAddSingleton(sp =>
        {
            var opts = sp.GetRequiredService<IOptions<QdrantOptions>>().Value;
            return new QdrantClient(
                host: opts.Host,
                port: opts.GrpcPort,
                https: opts.Https,
                apiKey: string.IsNullOrWhiteSpace(opts.ApiKey) ? null : opts.ApiKey);
        });

        services.TryAddSingleton<IVectorStore, QdrantVectorStore>();
        return services;
    }
}
