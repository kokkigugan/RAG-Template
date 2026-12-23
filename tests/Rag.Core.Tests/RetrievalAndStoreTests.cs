using Rag.Core.Models;
using Rag.Core.Retrieval;
using Rag.VectorStores.InMemory;
using Xunit;

namespace Rag.Core.Tests;

public sealed class RetrievalAndStoreTests
{
    [Fact]
    public void ReciprocalRankFusion_BoostsItemsPresentInBothLists()
    {
        var c1 = MakeChunk("c1", "only vector");
        var c2 = MakeChunk("c2", "both lists");
        var c3 = MakeChunk("c3", "only keyword");

        var vector = new List<SearchResult>
        {
            new() { Chunk = c1, Score = 0.9f, Mode = RetrievalMode.Vector },
            new() { Chunk = c2, Score = 0.85f, Mode = RetrievalMode.Vector }
        };
        var keyword = new List<SearchResult>
        {
            new() { Chunk = c2, Score = 0.8f, Mode = RetrievalMode.Keyword },
            new() { Chunk = c3, Score = 0.7f, Mode = RetrievalMode.Keyword }
        };

        var fused = ReciprocalRankFusion.Fuse(vector, keyword, k: 60);

        Assert.Equal("c2", fused[0].Chunk.Id);
        Assert.Equal(RetrievalMode.Hybrid, fused[0].Mode);
        Assert.NotNull(fused[0].VectorScore);
        Assert.NotNull(fused[0].KeywordScore);
    }

    [Fact]
    public void MmrReranker_PrefersDiverseChunkOverNearDuplicate()
    {
        var query = new float[] { 1f, 0f, 0f };
        var a = new SearchResult { Chunk = MakeChunk("a", "alpha"), Score = 0.95f, Embedding = new[] { 1f, 0f, 0f } };
        var aDup = new SearchResult { Chunk = MakeChunk("a_dup", "alpha dup"), Score = 0.94f, Embedding = new[] { 0.999f, 0.01f, 0f } };
        var b = new SearchResult { Chunk = MakeChunk("b", "beta"), Score = 0.80f, Embedding = new[] { 0.6f, 0.8f, 0f } };

        var reranker = new MmrReranker();
        var top2 = reranker.Rerank([a, aDup, b], query, topK: 2, lambda: 0.5);

        Assert.Equal("a", top2[0].Chunk.Id);
        Assert.Equal("b", top2[1].Chunk.Id);
    }

    [Fact]
    public async Task InMemoryStore_IsolatesTenantsAndFiltersMetadata()
    {
        var store = new InMemoryVectorStore();
        await store.InitializeAsync();

        var docA = MakeDoc("doc_a", "tenant-a");
        var docB = MakeDoc("doc_b", "tenant-b");

        await store.UpsertAsync(docA,
        [
            new VectorRecord
            {
                Chunk = MakeChunk("a:0", "Qdrant deployment guide", tenantId: "tenant-a", meta: new() { ["env"] = "prod" }),
                Embedding = new float[] { 1f, 0f, 0f }
            }
        ]);

        await store.UpsertAsync(docB,
        [
            new VectorRecord
            {
                Chunk = MakeChunk("b:0", "Qdrant staging guide", tenantId: "tenant-b", meta: new() { ["env"] = "staging" }),
                Embedding = new float[] { 1f, 0f, 0f }
            }
        ]);

        var tenantAResults = await store.SearchVectorAsync(new float[] { 1f, 0f, 0f }, new SearchOptions { TenantId = "tenant-a" }, 5);
        Assert.Single(tenantAResults);
        Assert.Equal("a:0", tenantAResults[0].Chunk.Id);

        var envFiltered = await store.SearchVectorAsync(new float[] { 1f, 0f, 0f }, new SearchOptions { MetadataFilters = new Dictionary<string, string> { ["env"] = "staging" } }, 5);
        Assert.Single(envFiltered);
        Assert.Equal("b:0", envFiltered[0].Chunk.Id);

        var deleted = await store.DeleteDocumentAsync("doc_a", "tenant-b");
        Assert.False(deleted);
        Assert.True(await store.DeleteDocumentAsync("doc_a", "tenant-a"));
    }

    [Fact]
    public async Task InMemoryStore_PersistsAndReloadsJsonSnapshot()
    {
        var path = Path.Combine(Path.GetTempPath(), $"rag-test-{Guid.NewGuid():N}.json");
        try
        {
            var opts = Microsoft.Extensions.Options.Options.Create(new InMemoryVectorStoreOptions { PersistencePath = path });
            var store1 = new InMemoryVectorStore(opts);
            await store1.UpsertAsync(MakeDoc("doc_1", "default"),
            [
                new VectorRecord { Chunk = MakeChunk("c1", "persisted text"), Embedding = new float[] { 0.5f, 0.5f } }
            ]);

            var store2 = new InMemoryVectorStore(opts);
            await store2.InitializeAsync();
            var docs = await store2.ListDocumentsAsync();

            Assert.Single(docs);
            Assert.Equal("doc_1", docs[0].Id);
        }
        finally
        {
            if (File.Exists(path)) File.Delete(path);
        }
    }

    private static DocumentRecord MakeDoc(string id, string tenant) => new()
    {
        Id = id,
        Title = id,
        Source = $"{id}.md",
        TenantId = tenant,
        ContentHash = "hash",
        ChunkCount = 1,
        SizeBytes = 100
    };

    private static TextChunk MakeChunk(string id, string content, string tenantId = "default", Dictionary<string, string>? meta = null) => new()
    {
        Id = id,
        DocumentId = id.Split(':')[0],
        DocumentTitle = "Test Doc",
        Source = "test.md",
        TenantId = tenantId,
        Content = content,
        EstimatedTokens = 10,
        Metadata = meta ?? new Dictionary<string, string>()
    };
}
