using System.Numerics.Tensors;

namespace Rag.Core.Retrieval;

public static class VectorMath
{
    /// <summary>
    /// Computes cosine similarity between two equal-length vectors in [-1, 1].
    /// Uses SIMD-accelerated TensorPrimitives.
    /// </summary>
    public static float CosineSimilarity(ReadOnlySpan<float> a, ReadOnlySpan<float> b)
    {
        if (a.Length == 0 || a.Length != b.Length)
        {
            return 0f;
        }

        var score = TensorPrimitives.CosineSimilarity(a, b);
        return float.IsNaN(score) || float.IsInfinity(score) ? 0f : score;
    }
}
