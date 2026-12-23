using Rag.Core.Abstractions;
using Rag.Core.Models;

namespace Rag.Core.Retrieval;

/// <summary>
/// Maximal Marginal Relevance (MMR) reranker to balance query relevance and chunk diversity.
/// Prevents packing the LLM context window with near-duplicate overlapping chunks.
/// </summary>
public sealed class MmrReranker : IReranker
{
    public IReadOnlyList<SearchResult> Rerank(
        IReadOnlyList<SearchResult> candidates,
        ReadOnlyMemory<float> queryEmbedding,
        int topK,
        double lambda = 0.7)
    {
        if (candidates.Count <= topK || topK <= 0)
        {
            return candidates.Take(Math.Max(0, topK)).ToList();
        }

        // Only apply embedding-based MMR when candidates carry embeddings.
        if (candidates.All(c => c.Embedding is null || c.Embedding.Value.IsEmpty))
        {
            return candidates.Take(topK).ToList();
        }

        lambda = Math.Clamp(lambda, 0.0, 1.0);
        var remaining = new List<SearchResult>(candidates);
        var selected = new List<SearchResult>(topK);

        // Precompute relevance to query (blend stored score with embedding similarity if available).
        var relevance = new Dictionary<string, double>(StringComparer.Ordinal);
        foreach (var c in remaining)
        {
            var sim = c.Embedding is { IsEmpty: false } emb && !queryEmbedding.IsEmpty
                ? VectorMath.CosineSimilarity(emb.Span, queryEmbedding.Span)
                : c.Score;
            relevance[c.Chunk.Id] = (c.Score * 0.5) + (sim * 0.5);
        }

        while (selected.Count < topK && remaining.Count > 0)
        {
            SearchResult? best = null;
            var bestScore = double.NegativeInfinity;
            var bestIdx = -1;

            for (var i = 0; i < remaining.Count; i++)
            {
                var candidate = remaining[i];
                var rel = relevance[candidate.Chunk.Id];

                double maxRedundancy = 0.0;
                if (selected.Count > 0 && candidate.Embedding is { IsEmpty: false } candEmb)
                {
                    foreach (var chosen in selected)
                    {
                        if (chosen.Embedding is { IsEmpty: false } chosenEmb)
                        {
                            var sim = VectorMath.CosineSimilarity(candEmb.Span, chosenEmb.Span);
                            if (sim > maxRedundancy)
                            {
                                maxRedundancy = sim;
                            }
                        }
                    }
                }

                var mmrScore = (lambda * rel) - ((1.0 - lambda) * maxRedundancy);
                if (mmrScore > bestScore)
                {
                    bestScore = mmrScore;
                    best = candidate;
                    bestIdx = i;
                }
            }

            if (best is null)
            {
                break;
            }

            selected.Add(best);
            remaining.RemoveAt(bestIdx);
        }

        return selected;
    }
}
