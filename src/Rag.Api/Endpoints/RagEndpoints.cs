using System.Text.Json;
using Microsoft.AspNetCore.Mvc;
using Rag.Api.Models;
using Rag.Core.Abstractions;
using Rag.Core.Models;

namespace Rag.Api.Endpoints;

public static class RagEndpoints
{
    private static readonly JsonSerializerOptions SseJsonOptions = new(JsonSerializerDefaults.Web);

    public static IEndpointRouteBuilder MapRagEndpoints(this IEndpointRouteBuilder app)
    {
        var api = app.MapGroup("/api").RequireRateLimiting("api");

        // --- Documents / Ingestion ---
        var docs = api.MapGroup("/documents").WithTags("Documents");

        docs.MapGet("/", async (
            [FromQuery] string? tenantId,
            IVectorStore store,
            CancellationToken ct) =>
        {
            await store.InitializeAsync(ct);
            var list = await store.ListDocumentsAsync(tenantId, ct);
            return Results.Ok(list);
        })
        .WithName("ListDocuments")
        .WithSummary("Lists indexed documents, optionally filtered by tenantId.");

        docs.MapGet("/{documentId}", async (
            string documentId,
            [FromQuery] string? tenantId,
            IVectorStore store,
            CancellationToken ct) =>
        {
            await store.InitializeAsync(ct);
            var doc = await store.GetDocumentAsync(documentId, tenantId, ct);
            return doc is null ? Results.NotFound() : Results.Ok(doc);
        })
        .WithName("GetDocument");

        docs.MapPost("/text", async (
            IngestTextRequest request,
            IRagPipeline pipeline,
            CancellationToken ct) =>
        {
            if (string.IsNullOrWhiteSpace(request.Content))
            {
                return Results.ValidationProblem(new Dictionary<string, string[]>
                {
                    ["content"] = ["Document content is required."]
                });
            }

            var result = await pipeline.IngestTextAsync(request, ct);
            return Results.Ok(result);
        })
        .WithName("IngestText")
        .WithSummary("Chunks, embeds, and indexes raw text or markdown content.");

        docs.MapPost("/upload", async (
            IFormFile file,
            [FromForm] string? title,
            [FromForm] string? tenantId,
            [FromForm] bool? skipIfUnchanged,
            IRagPipeline pipeline,
            CancellationToken ct) =>
        {
            if (file is null || file.Length == 0)
            {
                return Results.ValidationProblem(new Dictionary<string, string[]>
                {
                    ["file"] = ["A non-empty file is required."]
                });
            }

            await using var stream = file.OpenReadStream();
            var result = await pipeline.IngestFileAsync(
                stream,
                file.FileName,
                file.ContentType,
                title,
                tenantId ?? "default",
                metadata: null,
                skipIfUnchanged: skipIfUnchanged ?? true,
                cancellationToken: ct);

            return Results.Ok(result);
        })
        .DisableAntiforgery()
        .WithName("UploadDocument")
        .WithSummary("Uploads and indexes a document (.txt, .md, .html, .pdf, .docx, .json, .csv).");

        docs.MapDelete("/{documentId}", async (
            string documentId,
            [FromQuery] string? tenantId,
            IVectorStore store,
            CancellationToken ct) =>
        {
            await store.InitializeAsync(ct);
            var deleted = await store.DeleteDocumentAsync(documentId, tenantId, ct);
            return deleted ? Results.NoContent() : Results.NotFound();
        })
        .WithName("DeleteDocument");

        // --- Retrieval Debugging / Search ---
        api.MapPost("/search", async (
            SearchApiRequest request,
            IRagPipeline pipeline,
            CancellationToken ct) =>
        {
            if (string.IsNullOrWhiteSpace(request.Query))
            {
                return Results.ValidationProblem(new Dictionary<string, string[]>
                {
                    ["query"] = ["Query text is required."]
                });
            }

            var results = await pipeline.RetrieveAsync(request.Query, new SearchOptions
            {
                TopK = request.TopK,
                MinScore = request.MinScore,
                TenantId = request.TenantId,
                UseHybridSearch = request.UseHybridSearch,
                UseMmrReranking = request.UseMmrReranking,
                MmrLambda = request.MmrLambda,
                MetadataFilters = request.MetadataFilters
            }, ct);

            var dtos = results.Select(r => new SearchResultDto
            {
                ChunkId = r.Chunk.Id,
                DocumentId = r.Chunk.DocumentId,
                DocumentTitle = r.Chunk.DocumentTitle,
                Source = r.Chunk.Source,
                TenantId = r.Chunk.TenantId,
                ChunkIndex = r.Chunk.ChunkIndex,
                PageNumber = r.Chunk.PageNumber,
                HeadingPath = r.Chunk.HeadingPath,
                Content = r.Chunk.Content,
                Score = r.Score,
                VectorScore = r.VectorScore,
                KeywordScore = r.KeywordScore,
                Mode = r.Mode.ToString(),
                Metadata = r.Chunk.Metadata
            }).ToList();

            return Results.Ok(new SearchApiResponse
            {
                Query = request.Query,
                Count = dtos.Count,
                Results = dtos
            });
        })
        .WithTags("Retrieval")
        .WithName("SearchChunks")
        .WithSummary("Executes retrieval only (vector, keyword, or hybrid RRF + MMR) without LLM generation.");

        // --- Chat / Grounded QA ---
        var chat = api.MapGroup("/chat").WithTags("Chat");

        chat.MapPost("/", async (
            RagQuery query,
            IRagPipeline pipeline,
            CancellationToken ct) =>
        {
            if (string.IsNullOrWhiteSpace(query.Question))
            {
                return Results.ValidationProblem(new Dictionary<string, string[]>
                {
                    ["question"] = ["Question is required."]
                });
            }

            var response = await pipeline.QueryAsync(query, ct);
            return Results.Ok(response);
        })
        .WithName("ChatQuery")
        .WithSummary("Executes a grounded RAG query and returns the answer with citations and metrics.");

        chat.MapPost("/stream", async (
            RagQuery query,
            IRagPipeline pipeline,
            HttpResponse httpResponse,
            CancellationToken ct) =>
        {
            httpResponse.Headers.ContentType = "text/event-stream";
            httpResponse.Headers.CacheControl = "no-cache";
            httpResponse.Headers.Connection = "keep-alive";

            try
            {
                await foreach (var evt in pipeline.QueryStreamAsync(query, ct))
                {
                    var json = JsonSerializer.Serialize(evt, SseJsonOptions);
                    await httpResponse.WriteAsync($"data: {json}\n\n", ct);
                    await httpResponse.Body.FlushAsync(ct);
                }
            }
            catch (OperationCanceledException)
            {
                // Client disconnected mid-stream.
            }
            catch (Exception ex)
            {
                var err = JsonSerializer.Serialize(RagStreamEvent.ErrorEvent(ex.Message), SseJsonOptions);
                await httpResponse.WriteAsync($"data: {err}\n\n", CancellationToken.None);
                await httpResponse.Body.FlushAsync(CancellationToken.None);
            }
        })
        .WithName("ChatQueryStream")
        .WithSummary("Streams RAG citations, answer tokens, and metrics over Server-Sent Events (SSE).");

        return app;
    }
}
