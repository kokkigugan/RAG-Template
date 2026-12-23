using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Runtime.CompilerServices;
using System.Text;
using System.Text.Json;
using Rag.Core.Models;

namespace Rag.Web.Services;

public sealed class RagApiClient(HttpClient http)
{
    private static readonly JsonSerializerOptions JsonOptions = new(JsonSerializerDefaults.Web);

    public async Task<SystemInfoDto?> GetSystemInfoAsync(CancellationToken ct = default)
    {
        try
        {
            return await http.GetFromJsonAsync<SystemInfoDto>("api/info", JsonOptions, ct);
        }
        catch
        {
            return null;
        }
    }

    public async Task<IReadOnlyList<DocumentRecord>> ListDocumentsAsync(string? tenantId = null, CancellationToken ct = default)
    {
        var url = string.IsNullOrWhiteSpace(tenantId)
            ? "api/documents"
            : $"api/documents?tenantId={Uri.EscapeDataString(tenantId)}";

        var docs = await http.GetFromJsonAsync<List<DocumentRecord>>(url, JsonOptions, ct);
        return docs ?? [];
    }

    public async Task<IngestionResult?> IngestTextAsync(IngestTextRequest request, CancellationToken ct = default)
    {
        var resp = await http.PostAsJsonAsync("api/documents/text", request, JsonOptions, ct);
        resp.EnsureSuccessStatusCode();
        return await resp.Content.ReadFromJsonAsync<IngestionResult>(JsonOptions, ct);
    }

    public async Task<IngestionResult?> UploadFileAsync(
        Stream fileStream,
        string fileName,
        string contentType,
        string? title = null,
        string tenantId = "default",
        CancellationToken ct = default)
    {
        using var form = new MultipartFormDataContent();
        var streamContent = new StreamContent(fileStream);
        streamContent.Headers.ContentType = new MediaTypeHeaderValue(
            string.IsNullOrWhiteSpace(contentType) ? "application/octet-stream" : contentType);

        form.Add(streamContent, "file", fileName);
        if (!string.IsNullOrWhiteSpace(title))
        {
            form.Add(new StringContent(title), "title");
        }
        form.Add(new StringContent(tenantId), "tenantId");

        var resp = await http.PostAsync("api/documents/upload", form, ct);
        resp.EnsureSuccessStatusCode();
        return await resp.Content.ReadFromJsonAsync<IngestionResult>(JsonOptions, ct);
    }

    public async Task<bool> DeleteDocumentAsync(string documentId, string? tenantId = null, CancellationToken ct = default)
    {
        var url = string.IsNullOrWhiteSpace(tenantId)
            ? $"api/documents/{Uri.EscapeDataString(documentId)}"
            : $"api/documents/{Uri.EscapeDataString(documentId)}?tenantId={Uri.EscapeDataString(tenantId)}";

        var resp = await http.DeleteAsync(url, ct);
        return resp.IsSuccessStatusCode;
    }

    public async Task<SearchApiDto?> SearchAsync(SearchRequestDto request, CancellationToken ct = default)
    {
        var resp = await http.PostAsJsonAsync("api/search", request, JsonOptions, ct);
        resp.EnsureSuccessStatusCode();
        return await resp.Content.ReadFromJsonAsync<SearchApiDto>(JsonOptions, ct);
    }

    public async IAsyncEnumerable<RagStreamEvent> StreamChatAsync(
        RagQuery query,
        [EnumeratorCancellation] CancellationToken ct = default)
    {
        using var req = new HttpRequestMessage(HttpMethod.Post, "api/chat/stream")
        {
            Content = new StringContent(JsonSerializer.Serialize(query, JsonOptions), Encoding.UTF8, "application/json")
        };

        using var resp = await http.SendAsync(req, HttpCompletionOption.ResponseHeadersRead, ct);
        resp.EnsureSuccessStatusCode();

        await using var stream = await resp.Content.ReadAsStreamAsync(ct);
        using var reader = new StreamReader(stream);

        while (!ct.IsCancellationRequested && await reader.ReadLineAsync(ct) is { } line)
        {
            if (string.IsNullOrWhiteSpace(line) || !line.StartsWith("data:", StringComparison.Ordinal))
            {
                continue;
            }

            var payload = line[5..].Trim();
            if (string.IsNullOrEmpty(payload))
            {
                continue;
            }

            var evt = JsonSerializer.Deserialize<RagStreamEvent>(payload, JsonOptions);
            if (evt is not null)
            {
                yield return evt;
            }
        }
    }
}

public sealed record SystemInfoDto(
    string Service,
    string DotNetVersion,
    string AiProvider,
    string? ProviderEndpoint,
    string ChatModel,
    string EmbeddingModel,
    string VectorStore,
    bool VectorStoreHealthy,
    bool ProviderConfigured,
    int IndexedDocuments);

public sealed record SearchRequestDto(
    string Query,
    int TopK = 5,
    float MinScore = 0f,
    string? TenantId = null,
    bool UseHybridSearch = true,
    bool UseMmrReranking = true,
    double MmrLambda = 0.7);

public sealed record SearchApiDto(
    string Query,
    int Count,
    IReadOnlyList<SearchHitDto> Results);

public sealed record SearchHitDto(
    string ChunkId,
    string DocumentId,
    string DocumentTitle,
    string Source,
    string TenantId,
    int ChunkIndex,
    int? PageNumber,
    string? HeadingPath,
    string Content,
    float Score,
    float? VectorScore,
    float? KeywordScore,
    string Mode,
    IReadOnlyDictionary<string, string> Metadata);
