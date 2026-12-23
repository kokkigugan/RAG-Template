using System.Runtime.CompilerServices;
using Microsoft.Extensions.AI;
using Microsoft.Extensions.DependencyInjection;
using Rag.Core.Abstractions;
using Rag.Core.DependencyInjection;
using Rag.Core.Models;
using Rag.VectorStores.InMemory;
using Xunit;

namespace Rag.Core.Tests;

public sealed class PipelineIntegrationTests
{
    [Fact]
    public async Task Pipeline_IngestsDeduplicatesQueriesAndStreams()
    {
        var services = new ServiceCollection();
        services.AddLogging();
        services.AddSingleton<IEmbeddingGenerator<string, Embedding<float>>, FakeEmbeddingGenerator>();
        services.AddSingleton<IChatClient, FakeChatClient>();
        services.AddRagCore();
        services.AddInMemoryVectorStore();

        await using var provider = services.BuildServiceProvider();
        using var scope = provider.CreateScope();
        var pipeline = scope.ServiceProvider.GetRequiredService<IRagPipeline>();

        var first = await pipeline.IngestTextAsync(new IngestTextRequest
        {
            Title = "Qdrant Guide",
            Source = "qdrant.md",
            Content = "# Qdrant\nQdrant is a high-performance vector database supporting payload filters and HNSW indexing.",
            ContentType = "text/markdown"
        });
        Assert.False(first.SkippedAsDuplicate);
        Assert.Equal(1, first.Document.ChunkCount);

        var second = await pipeline.IngestTextAsync(new IngestTextRequest
        {
            Title = "Qdrant Guide",
            Source = "qdrant.md",
            Content = "# Qdrant\nQdrant is a high-performance vector database supporting payload filters and HNSW indexing.",
            ContentType = "text/markdown"
        });
        Assert.True(second.SkippedAsDuplicate);

        var response = await pipeline.QueryAsync(new RagQuery
        {
            Question = "What indexing does Qdrant support?"
        });
        Assert.NotEmpty(response.Citations);
        Assert.Contains("[1]", response.Answer);
        Assert.True(response.Metrics.TotalMs >= 0);

        var events = new List<RagStreamEvent>();
        await foreach (var evt in pipeline.QueryStreamAsync(new RagQuery { Question = "Tell me about Qdrant filters" }))
        {
            events.Add(evt);
        }

        Assert.Contains(events, e => e.Type == "citations" && e.Citations?.Count > 0);
        Assert.Contains(events, e => e.Type == "delta");
        Assert.Contains(events, e => e.Type == "completed" && e.Metrics is not null);
    }

    private sealed class FakeEmbeddingGenerator : IEmbeddingGenerator<string, Embedding<float>>
    {
        public EmbeddingGeneratorMetadata Metadata { get; } = new("fake-embedder");

        public Task<GeneratedEmbeddings<Embedding<float>>> GenerateAsync(
            IEnumerable<string> values,
            EmbeddingGenerationOptions? options = null,
            CancellationToken cancellationToken = default)
        {
            var list = values.Select(v =>
            {
                var lower = v.ToLowerInvariant();
                var vec = new float[]
                {
                    lower.Contains("qdrant") ? 1f : 0.1f,
                    lower.Contains("hnsw") || lower.Contains("index") ? 0.9f : 0.1f,
                    lower.Contains("filter") ? 0.8f : 0.1f,
                    0.2f
                };
                return new Embedding<float>(vec);
            }).ToList();

            return Task.FromResult(new GeneratedEmbeddings<Embedding<float>>(list));
        }

        public object? GetService(Type serviceType, object? serviceKey = null) => null;
        public void Dispose() { }
    }

    private sealed class FakeChatClient : IChatClient
    {
        public ChatClientMetadata Metadata { get; } = new("fake-chat");

        public Task<ChatResponse> GetResponseAsync(
            IEnumerable<ChatMessage> messages,
            ChatOptions? options = null,
            CancellationToken cancellationToken = default)
        {
            return Task.FromResult(new ChatResponse(new ChatMessage(ChatRole.Assistant, "Qdrant supports HNSW indexing and payload filters [1]."))
            {
                ModelId = "fake-gpt",
                Usage = new UsageDetails { InputTokenCount = 42, OutputTokenCount = 12 }
            });
        }

        public async IAsyncEnumerable<ChatResponseUpdate> GetStreamingResponseAsync(
            IEnumerable<ChatMessage> messages,
            ChatOptions? options = null,
            [EnumeratorCancellation] CancellationToken cancellationToken = default)
        {
            yield return new ChatResponseUpdate(ChatRole.Assistant, "Qdrant supports ") { ModelId = "fake-gpt" };
            yield return new ChatResponseUpdate(ChatRole.Assistant, "payload filters [1].") { ModelId = "fake-gpt" };
            await Task.CompletedTask;
        }

        public object? GetService(Type serviceType, object? serviceKey = null) => null;
        public void Dispose() { }
    }
}
