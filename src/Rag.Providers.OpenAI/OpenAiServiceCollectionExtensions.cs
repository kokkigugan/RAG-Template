using System.ClientModel;
using Microsoft.Extensions.AI;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using OpenAI;
using Rag.Core.Diagnostics;

namespace Rag.Providers.OpenAI;

public static class OpenAiServiceCollectionExtensions
{
    /// <summary>
    /// Registers IChatClient and IEmbeddingGenerator backed by OpenAI or an OpenAI-compatible
    /// local endpoint (e.g., LM Studio, vLLM, llama.cpp server).
    /// </summary>
    public static IServiceCollection AddRagOpenAi(
        this IServiceCollection services,
        IConfiguration configuration,
        Action<OpenAiOptions>? configure = null)
    {
        services.Configure<OpenAiOptions>(configuration.GetSection(OpenAiOptions.SectionName));
        if (configure is not null)
        {
            services.Configure(configure);
        }

        services.TryAddEnumerable(ServiceDescriptor.Singleton<IValidateOptions<OpenAiOptions>, OpenAiOptionsValidator>());

        services.TryAddSingleton(sp =>
        {
            var opts = sp.GetRequiredService<IOptions<OpenAiOptions>>().Value;
            return CreateClient(opts);
        });

        services.TryAddSingleton<IChatClient>(sp =>
        {
            var opts = sp.GetRequiredService<IOptions<OpenAiOptions>>().Value;
            var client = sp.GetRequiredService<OpenAIClient>();
            var loggerFactory = sp.GetService<ILoggerFactory>();

            var inner = client.GetChatClient(opts.ChatModel).AsIChatClient();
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
            var opts = sp.GetRequiredService<IOptions<OpenAiOptions>>().Value;
            var client = sp.GetRequiredService<OpenAIClient>();
            var loggerFactory = sp.GetService<ILoggerFactory>();

            var inner = client.GetEmbeddingClient(opts.EmbeddingModel)
                .AsIEmbeddingGenerator(opts.EmbeddingDimensions);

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

    private static OpenAIClient CreateClient(OpenAiOptions opts)
    {
        var apiKey = string.IsNullOrWhiteSpace(opts.ApiKey) ? "local-no-key" : opts.ApiKey;
        if (!string.IsNullOrWhiteSpace(opts.Endpoint))
        {
            var clientOptions = new OpenAIClientOptions { Endpoint = new Uri(opts.Endpoint, UriKind.Absolute) };
            return new OpenAIClient(new ApiKeyCredential(apiKey), clientOptions);
        }

        return new OpenAIClient(apiKey);
    }
}
