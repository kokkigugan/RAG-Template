using System.Threading.RateLimiting;
using Microsoft.AspNetCore.RateLimiting;
using Microsoft.Extensions.Diagnostics.HealthChecks;
using Microsoft.Extensions.Options;
using Rag.Api.Endpoints;
using Rag.Api.Models;
using Rag.Core.Abstractions;
using Rag.Core.DependencyInjection;
using Rag.Providers.Ollama;
using Rag.Providers.OpenAI;
using Rag.VectorStores.InMemory;
using Rag.VectorStores.PgVector;
using Rag.VectorStores.Qdrant;

var builder = WebApplication.CreateBuilder(args);

builder.Services.AddProblemDetails();
builder.Services.AddOpenApi();

var allowedOrigins = builder.Configuration.GetSection("Cors:AllowedOrigins").Get<string[]>() ?? ["http://localhost:5090"];
builder.Services.AddCors(options =>
{
    options.AddDefaultPolicy(policy =>
        policy.WithOrigins(allowedOrigins)
              .AllowAnyHeader()
              .AllowAnyMethod());
});

builder.Services.AddRateLimiter(options =>
{
    options.RejectionStatusCode = StatusCodes.Status429TooManyRequests;
    options.AddFixedWindowLimiter("api", limiter =>
    {
        limiter.PermitLimit = 60;
        limiter.Window = TimeSpan.FromMinutes(1);
        limiter.QueueProcessingOrder = QueueProcessingOrder.OldestFirst;
        limiter.QueueLimit = 10;
    });
});

// Core RAG pipeline + built-in parsers, chunker, MMR reranker, query rewriter
builder.Services.AddRagCore(builder.Configuration);

// AI Provider selector: Ollama (default local LLM) | OpenAI (or OpenAI-compatible: LM Studio, vLLM, llama.cpp)
var aiProvider = builder.Configuration["AI:Provider"] ?? "Ollama";
switch (aiProvider.Trim().ToLowerInvariant())
{
    case "openai":
        builder.Services.AddRagOpenAi(builder.Configuration);
        break;
    default:
        builder.Services.AddRagOllama(builder.Configuration);
        break;
}

// Vector Store selector: InMemory (default) | Qdrant | PgVector
var vectorStoreProvider = builder.Configuration["VectorStore:Provider"] ?? "InMemory";
switch (vectorStoreProvider.Trim().ToLowerInvariant())
{
    case "qdrant":
        builder.Services.AddQdrantVectorStore(builder.Configuration);
        break;
    case "pgvector":
    case "postgres":
    case "postgresql":
        builder.Services.AddPgVectorStore(builder.Configuration);
        break;
    default:
        builder.Services.AddInMemoryVectorStore(builder.Configuration);
        break;
}

builder.Services.AddHealthChecks()
    .AddCheck<VectorStoreHealthCheck>("vector_store");

var app = builder.Build();

app.UseExceptionHandler();
app.UseCors();
app.UseRateLimiter();

if (app.Environment.IsDevelopment())
{
    app.MapOpenApi();
}

app.MapGet("/health/live", () => Results.Ok(new { status = "alive" }))
    .WithTags("System");

app.MapGet("/health/ready", async (IVectorStore store, CancellationToken ct) =>
{
    var healthy = await store.HealthCheckAsync(ct);
    return healthy
        ? Results.Ok(new { status = "ready", vectorStore = store.ProviderName })
        : Results.Json(new { status = "unhealthy", vectorStore = store.ProviderName }, statusCode: StatusCodes.Status503ServiceUnavailable);
})
.WithTags("System");

app.MapGet("/api/info", async (
    IVectorStore store,
    IConfiguration config,
    IOptions<OllamaOptions> ollamaOptions,
    IOptions<OpenAiOptions> openAiOptions,
    CancellationToken ct) =>
{
    var activeProvider = config["AI:Provider"] ?? "Ollama";
    var isOpenAi = activeProvider.Equals("OpenAI", StringComparison.OrdinalIgnoreCase);

    var healthy = false;
    var docCount = 0;

    try
    {
        healthy = await store.HealthCheckAsync(ct);
        if (healthy)
        {
            await store.InitializeAsync(ct);
            var docs = await store.ListDocumentsAsync(cancellationToken: ct);
            docCount = docs.Count;
        }
    }
    catch
    {
        healthy = false;
    }

    var chatModel = isOpenAi ? openAiOptions.Value.ChatModel : ollamaOptions.Value.ChatModel;
    var embeddingModel = isOpenAi ? openAiOptions.Value.EmbeddingModel : ollamaOptions.Value.EmbeddingModel;
    var providerEndpoint = isOpenAi ? openAiOptions.Value.Endpoint : ollamaOptions.Value.Endpoint;
    var providerReady = !isOpenAi
        || !string.IsNullOrWhiteSpace(openAiOptions.Value.Endpoint)
        || !string.IsNullOrWhiteSpace(openAiOptions.Value.ApiKey);

    return Results.Ok(new SystemInfoResponse
    {
        Service = "Rag.Api",
        DotNetVersion = Environment.Version.ToString(),
        AiProvider = isOpenAi ? "OpenAI" : "Ollama",
        ProviderEndpoint = string.IsNullOrWhiteSpace(providerEndpoint) ? null : providerEndpoint,
        ChatModel = chatModel,
        EmbeddingModel = embeddingModel,
        VectorStore = store.ProviderName,
        VectorStoreHealthy = healthy,
        ProviderConfigured = providerReady,
        IndexedDocuments = docCount
    });
})
.WithTags("System")
.WithName("GetSystemInfo");

app.MapRagEndpoints();

app.Run();

public sealed class VectorStoreHealthCheck(IVectorStore store) : IHealthCheck
{
    public async Task<HealthCheckResult> CheckHealthAsync(
        HealthCheckContext context,
        CancellationToken cancellationToken = default)
    {
        var healthy = await store.HealthCheckAsync(cancellationToken);
        return healthy
            ? HealthCheckResult.Healthy($"Vector store '{store.ProviderName}' is reachable.")
            : HealthCheckResult.Unhealthy($"Vector store '{store.ProviderName}' is unavailable.");
    }
}

public partial class Program;
