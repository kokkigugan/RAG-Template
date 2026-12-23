using System.Diagnostics;
using System.Net.Http.Json;
using System.Text.Json;
using Rag.Core.Models;

// =========================================================================
// Rag.Eval — Self-Service RAG Evaluation CLI
// Evaluates retrieval quality (HitRate@K, Recall@K, MRR), citation coverage,
// expected-term grounding, and latency p50/p95 against a running Rag.Api.
//
// Usage:
//   dotnet run --project tools/Rag.Eval -- --api http://localhost:5080 --dataset tools/Rag.Eval/Datasets/sample-eval.json --out eval-report.json
// =========================================================================

var apiUrl = GetArg(args, "--api") ?? "http://localhost:5080";
var datasetPath = GetArg(args, "--dataset") ?? Path.Combine(AppContext.BaseDirectory, "Datasets", "sample-eval.json");
var outputPath = GetArg(args, "--out");
var retrievalOnly = args.Contains("--retrieval-only", StringComparer.OrdinalIgnoreCase);

if (!File.Exists(datasetPath))
{
    Console.Error.WriteLine($"Dataset file not found: {datasetPath}");
    return 1;
}

var jsonOptions = new JsonSerializerOptions(JsonSerializerDefaults.Web) { WriteIndented = true };
var cases = JsonSerializer.Deserialize<List<EvalCase>>(await File.ReadAllTextAsync(datasetPath), jsonOptions) ?? [];
if (cases.Count == 0)
{
    Console.Error.WriteLine("Dataset contains no evaluation cases.");
    return 1;
}

using var http = new HttpClient { BaseAddress = new Uri(apiUrl.TrimEnd('/') + "/"), Timeout = TimeSpan.FromMinutes(2) };

Console.WriteLine($"Running {cases.Count} eval case(s) against {apiUrl} (mode: {(retrievalOnly ? "retrieval-only" : "end-to-end")})...\n");

var results = new List<EvalCaseResult>();
var latencies = new List<double>();

foreach (var test in cases)
{
    var sw = Stopwatch.StartNew();
    IReadOnlyList<string> retrievedSources;
    var hasCitations = false;
    double termCoverage = 0;
    string? answer = null;

    if (retrievalOnly)
    {
        var resp = await http.PostAsJsonAsync("api/search", new
        {
            query = test.Question,
            topK = test.TopK,
            useHybridSearch = true,
            useMmrReranking = true
        }, jsonOptions);
        resp.EnsureSuccessStatusCode();
        var body = await resp.Content.ReadFromJsonAsync<SearchResp>(jsonOptions);
        retrievedSources = body?.Results.Select(r => r.Source).ToList() ?? [];
        var combinedContent = string.Join(" ", body?.Results.Select(r => r.Content) ?? []).ToLowerInvariant();
        termCoverage = ComputeTermCoverage(test.ExpectedTerms, combinedContent);
    }
    else
    {
        var resp = await http.PostAsJsonAsync("api/chat", new RagQuery
        {
            Question = test.Question,
            Search = new SearchOptions { TopK = test.TopK }
        }, jsonOptions);
        resp.EnsureSuccessStatusCode();
        var body = await resp.Content.ReadFromJsonAsync<RagResponse>(jsonOptions);
        answer = body?.Answer ?? string.Empty;
        retrievedSources = body?.Citations.Select(c => c.Source).ToList() ?? [];
        hasCitations = body?.Citations.Count > 0 && answer.Contains('[') && answer.Contains(']');
        termCoverage = ComputeTermCoverage(test.ExpectedTerms, answer.ToLowerInvariant());
    }

    sw.Stop();
    latencies.Add(sw.Elapsed.TotalMilliseconds);

    var (hit, recall, rr) = ComputeRetrievalMetrics(test.ExpectedSources, retrievedSources);
    results.Add(new EvalCaseResult(
        test.Id,
        test.Question,
        hit,
        recall,
        rr,
        termCoverage,
        hasCitations,
        sw.Elapsed.TotalMilliseconds,
        retrievedSources.Distinct().ToList()));

    Console.WriteLine(
        $"[{test.Id}] Hit={(hit ? "YES" : "NO ")} Recall={recall:F2} RR={rr:F2} Terms={termCoverage:F2} Latency={sw.Elapsed.TotalMilliseconds:F0}ms");
}

latencies.Sort();
var summary = new EvalReport(
    Timestamp: DateTimeOffset.UtcNow,
    ApiUrl: apiUrl,
    TotalCases: results.Count,
    HitRateAtK: results.Average(r => r.Hit ? 1.0 : 0.0),
    MeanRecallAtK: results.Average(r => r.Recall),
    Mrr: results.Average(r => r.ReciprocalRank),
    MeanTermCoverage: results.Average(r => r.TermCoverage),
    CitationRate: retrievalOnly ? null : results.Average(r => r.HasInlineCitations ? 1.0 : 0.0),
    LatencyP50Ms: Percentile(latencies, 0.50),
    LatencyP95Ms: Percentile(latencies, 0.95),
    Cases: results);

Console.WriteLine("\n=== Summary ===");
Console.WriteLine($"HitRate@K        : {summary.HitRateAtK:P1}");
Console.WriteLine($"Mean Recall@K    : {summary.MeanRecallAtK:P1}");
Console.WriteLine($"MRR              : {summary.Mrr:F3}");
Console.WriteLine($"Term Coverage    : {summary.MeanTermCoverage:P1}");
if (summary.CitationRate.HasValue)
{
    Console.WriteLine($"Citation Rate    : {summary.CitationRate.Value:P1}");
}
Console.WriteLine($"Latency p50 / p95: {summary.LatencyP50Ms:F0}ms / {summary.LatencyP95Ms:F0}ms");

if (!string.IsNullOrWhiteSpace(outputPath))
{
    var dir = Path.GetDirectoryName(outputPath);
    if (!string.IsNullOrEmpty(dir))
    {
        Directory.CreateDirectory(dir);
    }
    await File.WriteAllTextAsync(outputPath, JsonSerializer.Serialize(summary, jsonOptions));
    Console.WriteLine($"\nSaved report to {outputPath}");
}

return summary.HitRateAtK >= 0.5 ? 0 : 2;

static string? GetArg(string[] args, string key)
{
    var idx = Array.FindIndex(args, a => a.Equals(key, StringComparison.OrdinalIgnoreCase));
    return idx >= 0 && idx + 1 < args.Length ? args[idx + 1] : null;
}

static double ComputeTermCoverage(IReadOnlyList<string> expectedTerms, string haystack)
{
    if (expectedTerms.Count == 0)
    {
        return 1.0;
    }

    var hits = expectedTerms.Count(t => haystack.Contains(t.ToLowerInvariant(), StringComparison.Ordinal));
    return (double)hits / expectedTerms.Count;
}

static (bool Hit, double Recall, double ReciprocalRank) ComputeRetrievalMetrics(
    IReadOnlyList<string> expectedSources,
    IReadOnlyList<string> retrievedSources)
{
    if (expectedSources.Count == 0)
    {
        return (true, 1.0, 1.0);
    }

    var matched = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
    double rr = 0;

    for (var i = 0; i < retrievedSources.Count; i++)
    {
        var source = Path.GetFileName(retrievedSources[i]);
        foreach (var expected in expectedSources)
        {
            if (source.Equals(Path.GetFileName(expected), StringComparison.OrdinalIgnoreCase) ||
                retrievedSources[i].Contains(expected, StringComparison.OrdinalIgnoreCase))
            {
                matched.Add(expected);
                if (rr == 0)
                {
                    rr = 1.0 / (i + 1);
                }
            }
        }
    }

    var recall = (double)matched.Count / expectedSources.Count;
    return (matched.Count > 0, recall, rr);
}

static double Percentile(List<double> sorted, double p)
{
    if (sorted.Count == 0)
    {
        return 0;
    }
    var index = (int)Math.Ceiling(p * sorted.Count) - 1;
    return sorted[Math.Clamp(index, 0, sorted.Count - 1)];
}

sealed record EvalCase(string Id, string Question, IReadOnlyList<string> ExpectedSources, IReadOnlyList<string> ExpectedTerms, int TopK = 5);
sealed record SearchResp(IReadOnlyList<SearchHit> Results);
sealed record SearchHit(string Source, string Content);
sealed record EvalCaseResult(string Id, string Question, bool Hit, double Recall, double ReciprocalRank, double TermCoverage, bool HasInlineCitations, double LatencyMs, IReadOnlyList<string> RetrievedSources);
sealed record EvalReport(DateTimeOffset Timestamp, string ApiUrl, int TotalCases, double HitRateAtK, double MeanRecallAtK, double Mrr, double MeanTermCoverage, double? CitationRate, double LatencyP50Ms, double LatencyP95Ms, IReadOnlyList<EvalCaseResult> Cases);
