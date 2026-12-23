using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Rag.Core.Abstractions;

namespace Rag.VectorStores.PgVector;

public static class PgVectorServiceCollectionExtensions
{
    public static IServiceCollection AddPgVectorStore(
        this IServiceCollection services,
        IConfiguration configuration,
        Action<PgVectorOptions>? configure = null)
    {
        services.Configure<PgVectorOptions>(configuration.GetSection(PgVectorOptions.SectionName));
        if (configure is not null)
        {
            services.Configure(configure);
        }

        services.TryAddSingleton<IVectorStore, PgVectorStore>();
        return services;
    }
}
