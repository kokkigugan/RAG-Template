using Rag.Core.Models;

namespace Rag.Core.Retrieval;

/// <summary>
/// Combines dense vector and sparse keyword ranked lists using Reciprocal Rank Fusion (RRF).
/// </summary>
public static class ReciprocalRankFusion
{
    public static IReadOnlyList<SearchResult> Fuse(
        IReadOnlyList<SearchResult> vectorResults,
        IReadOnlyList<SearchResult> keywordResults,
        int k = 60,
        double vectorWeight = 0.65,
        double keywordWeight = 0.35)
    {
        var merged = new Dictionary<string, (SearchResult Result, double RrfScore, float? VectorScore, float? KeywordScore, bool InVector, bool InKeyword)>(StringComparer.Ordinal);

        for (var i = 0; i < vectorResults.Count; i++)
        {
            var r = vectorResults[i];
            var contrib = vectorWeight / (k + i + 1);
            merged[r.Chunk.Id] = (r, contrib, r.Score, null, true, false);
        }

        for (var i = 0; i < keywordResults.Count; i++)
        {
            var r = keywordResults[i];
            var contrib = keywordWeight / (k + i + 1);

            if (merged.TryGetValue(r.Chunk.Id, out var existing))
            {
                merged[r.Chunk.Id] = (
                    existing.Result,
                    existing.RrfScore + contrib,
                    existing.VectorScore,
                    r.Score,
                    existing.InVector,
                    true);
            }
            else
            {
                merged[r.Chunk.Id] = (r, contrib, null, r.Score, false, true);
            }
        }

        var maxPossible = (vectorWeight + keywordWeight) / (k + 1);

        return merged.Values
            .OrderByDescending(x => x.RrfScore)
            .Select(x => x.Result with
            {
                Score = (float)Math.Clamp(x.RrfScore / maxPossible, 0.0, 1.0),
                VectorScore = x.VectorScore,
                KeywordScore = x.KeywordScore,
                Mode = x.InVector && x.InKeyword
                    ? RetrievalMode.Hybrid
                    : x.InVector
                        ? RetrievalMode.Vector
                        : RetrievalMode.Keyword
            })
            .ToList();
    }
}
