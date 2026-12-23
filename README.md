# .NET 11 Local RAG Platform Starter Kit & Template

A reusable, production-oriented **local-first Retrieval-Augmented Generation (RAG)** starter kit built with **.NET 11**, **`Microsoft.Extensions.AI`**, **Ollama** (plus optional **OpenAI-compatible** servers like LM Studio, vLLM, or llama.cpp), pluggable vector stores (**InMemory**, **Qdrant**, **PostgreSQL / pgvector**), a **Minimal API**, a **Blazor Web App** chat & inspection UI, an **evaluation CLI**, **`dotnet new` template scaffolding**, and **architecture docs / ADRs**.

## What Is Included

| Asset Category | Included Assets |
| --- | --- |
| **Templates** | `.template.config/template.json` (`dotnet new rag-dotnet`) + `scripts/new-rag-service.ps1` |
| **Core Library** | `src/Rag.Core` — parsers (TXT, MD, HTML, PDF, DOCX), heading-aware recursive chunker, RRF hybrid fusion, MMR reranker, prompt grounding, OpenTelemetry `RagTelemetry` |
| **AI Providers** | `src/Rag.Providers.Ollama` (default local LLM via `OllamaSharp`, no API key) + `src/Rag.Providers.OpenAI` (optional OpenAI / LM Studio / vLLM / llama.cpp compatible endpoint) |
| **Vector Stores** | `InMemory` (default, optional JSON snapshot), `Qdrant` (gRPC + payload indexes, 768 dims), `PgVector` (HNSW + native `tsvector` FTS, 768 dims) |
| **API Host** | `src/Rag.Api` — Minimal API with OpenAPI, SSE streaming chat, upload/text ingestion, retrieval-only `/api/search`, health checks, rate limiting |
| **Web UI** | `src/Rag.Web` — Blazor Interactive Server UI: streaming Chat with inline citation inspector, Knowledge Base manager, and Retrieval Inspector |
| **Evaluation** | `tools/Rag.Eval` — CLI measuring HitRate@K, Recall@K, MRR, Term Coverage, Citation Rate, and p50/p95 latency |
| **Docs & ADRs** | `docs/` — architecture diagrams, getting started, vector store trade-off guide, evaluation playbook, production checklist, ADRs |
| **Tests** | `tests/Rag.Core.Tests` — xUnit unit & end-to-end pipeline tests (zero external services required) |

## Quick Start (100% Local, Zero API Keys)

```powershell
# 1. Run tests (no Ollama or database required)
dotnet test

# 2. Pull local chat & embedding models with Ollama
ollama pull llama3.2
ollama pull nomic-embed-text

# 3. Start the API (http://localhost:5080)
dotnet run --project src/Rag.Api

# 4. In a second terminal, start the Blazor UI (http://localhost:5090)
dotnet run --project src/Rag.Web

# 5. Seed sample knowledge-base docs
.\scripts\seed-sample-docs.ps1

# 6. Run the self-service evaluation harness
dotnet run --project tools/Rag.Eval -- --api http://localhost:5080 --retrieval-only
```

## Use as a `dotnet new` Template

```powershell
.\scripts\new-rag-service.ps1 `
    -Name "MyLocalRag" `
    -OutputDir "..\MyLocalRag" `
    -VectorStore Qdrant `
    -AiProvider Ollama
```

Or install manually:

```powershell
dotnet new install .
dotnet new rag-dotnet -n MyLocalRag -o ..\MyLocalRag --VectorStore PgVector --AiProvider Ollama
```

## Optional Docker Services

```powershell
# Local Ollama server
docker compose --profile ollama up -d
docker compose exec ollama ollama pull llama3.2
docker compose exec ollama ollama pull nomic-embed-text

# Qdrant (gRPC :6334, HTTP :6333)
docker compose --profile qdrant up -d

# PostgreSQL + pgvector (:5432)
docker compose --profile pgvector up -d
```

See the full documentation in [`docs/README.md`](docs/README.md).
