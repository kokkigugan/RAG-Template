using System.Text.RegularExpressions;

namespace Rag.Core.Retrieval;

/// <summary>
/// Lightweight BM25-inspired lexical scorer for zero-dependency keyword/hybrid retrieval.
/// </summary>
public static partial class LexicalScorer
{
    private static readonly HashSet<string> StopWords = new(StringComparer.OrdinalIgnoreCase)
    {
        "a", "an", "and", "are", "as", "at", "be", "by", "for", "from", "has", "have",
        "in", "is", "it", "of", "on", "or", "that", "the", "this", "to", "was", "were",
        "what", "when", "where", "which", "who", "will", "with", "how", "can", "does", "do"
    };

    public static IReadOnlyList<string> Tokenize(string text)
    {
        if (string.IsNullOrWhiteSpace(text))
        {
            return [];
        }

        var tokens = new List<string>();
        foreach (Match match in WordRegex().Matches(text.ToLowerInvariant()))
        {
            var word = match.Value;
            if (word.Length >= 2 && !StopWords.Contains(word))
            {
                tokens.Add(word);
            }
        }

        return tokens;
    }

    public static float Score(IReadOnlyList<string> queryTerms, string documentText, double avgDocLength = 120.0)
    {
        if (queryTerms.Count == 0 || string.IsNullOrWhiteSpace(documentText))
        {
            return 0f;
        }

        var docTokens = Tokenize(documentText);
        if (docTokens.Count == 0)
        {
            return 0f;
        }

        var tf = new Dictionary<string, int>(StringComparer.Ordinal);
        foreach (var token in docTokens)
        {
            tf[token] = tf.GetValueOrDefault(token) + 1;
        }

        const double k1 = 1.5;
        const double b = 0.75;
        var norm = k1 * (1 - b + b * (docTokens.Count / Math.Max(1.0, avgDocLength)));

        double score = 0;
        var uniqueTerms = queryTerms.Distinct(StringComparer.Ordinal);
        foreach (var term in uniqueTerms)
        {
            if (tf.TryGetValue(term, out var freq))
            {
                score += (freq * (k1 + 1)) / (freq + norm);
            }
        }

        // Normalize loosely into [0, 1] range for display consistency
        return (float)(score / (score + 1.5));
    }

    [GeneratedRegex(@"[a-z0-9]+")]
    private static partial Regex WordRegex();
}
