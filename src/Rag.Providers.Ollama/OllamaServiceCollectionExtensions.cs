using Microsoft.Extensions.AI;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using OllamaSharp;
using Rag.Core.Diagnostics;

namespace Rag.Providers.Ollama;

public static class OllamaServiceCollectionExtensions
{
    /// <summary>
    /// Registers IChatClient and IEmbeddingGenerator backed by a local Ollama instance,
    /// wrapped with Microsoft.Extensions.AI logging and OpenTelemetry middleware.
    /// </summary>
    public static IServiceCollection AddRagOllama(
        this IServiceCollection services,
        IConfiguration configuration,
        Action<OllamaOptions>? configure = null)
    {
        services.Configure<OllamaOptions>(configuration.GetSection(OllamaOptions.SectionName));
        if (configure is not null)
        {
            services.Configure(configure);
        }

        services.TryAddEnumerable(ServiceDescriptor.Singleton<IValidateOptions<OllamaOptions>, OllamaOptionsValidator>());

        services.TryAddSingleton<IChatClient>(sp =>
        {
            var opts = sp.GetRequiredService<IOptions<OllamaOptions>>().Value;
            var loggerFactory = sp.GetService<ILoggerFactory>();

            var http = new HttpClient
            {
                BaseAddress = new Uri(opts.Endpoint.TrimEnd('/') + "/"),
                Timeout = TimeSpan.FromSeconds(opts.RequestTimeoutSeconds)
            };

            IChatClient inner = new OllamaApiClient(http, opts.ChatModel);
            return inner.AsBuilder()
                .UseOpenTelemetry(loggerFactory, sourceName: RagTelemetry.ActivitySourceName, configure: o =>
                {
                    o.EnableSensitiveData = opts.EnableSensitiveTelemetry;
                })
                .UseLogging(loggerFactory)
                .Build(sp);
        });

        services.TryAddSingleton<IEmbeddingGenerator<string, Embedding<float>>>(sp =>
        {
            var opts = sp.GetRequiredService<IOptions<OllamaOptions>>().Value;
            var loggerFactory = sp.GetService<ILoggerFactory>();

            var http = new HttpClient
            {
                BaseAddress = new Uri(opts.Endpoint.TrimEnd('/') + "/"),
                Timeout = TimeSpan.FromSeconds(opts.RequestTimeoutSeconds)
            };

            IEmbeddingGenerator<string, Embedding<float>> inner = new OllamaApiClient(http, opts.EmbeddingModel);
            return inner.AsBuilder()
                .UseOpenTelemetry(loggerFactory, sourceName: RagTelemetry.ActivitySourceName, configure: o =>
                {
                    o.EnableSensitiveData = opts.EnableSensitiveTelemetry;
                })
                .UseLogging(loggerFactory)
                .Build(sp);
        });

        return services;
    }
}
