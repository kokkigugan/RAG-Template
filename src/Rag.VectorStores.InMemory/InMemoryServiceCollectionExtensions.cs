using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Rag.Core.Abstractions;

namespace Rag.VectorStores.InMemory;

public static class InMemoryServiceCollectionExtensions
{
    public static IServiceCollection AddInMemoryVectorStore(
        this IServiceCollection services,
        IConfiguration? configuration = null,
        Action<InMemoryVectorStoreOptions>? configure = null)
    {
        if (configuration is not null)
        {
            services.Configure<InMemoryVectorStoreOptions>(configuration.GetSection(InMemoryVectorStoreOptions.SectionName));
        }

        if (configure is not null)
        {
            services.Configure(configure);
        }

        services.TryAddSingleton<IVectorStore, InMemoryVectorStore>();
        return services;
    }
}
