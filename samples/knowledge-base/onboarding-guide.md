# Developer Onboarding Guide

Welcome to the reusable **.NET 11 Local RAG Starter Kit**.

## Quick Setup (100% Local, Zero Cloud Keys)

The default configuration runs completely locally using **Ollama** for chat + embeddings and **InMemory** with JSON snapshot persistence at `data/vector-store.ragstore.json`:

```powershell
# Pull local chat and embedding models (one time)
ollama pull llama3.2
ollama pull nomic-embed-text

# Start the API and Blazor Web UI
dotnet run --project src/Rag.Api
dotnet run --project src/Rag.Web
```

## Using LM Studio, vLLM, or llama.cpp Server

Set `AI:Provider` to `OpenAI` and point `OpenAI:Endpoint` at your local OpenAI-compatible server (for example, `http://localhost:1234/v1` for LM Studio).

## Switching Vector Stores

Change `VectorStore:Provider` in `appsettings.json` or environment variables:

- **InMemory**: Zero setup, ideal for local development, CI, and tests.
- **Qdrant**: Start `docker compose --profile qdrant up -d` and set `VectorStore__Provider=Qdrant`.
- **PgVector**: Start `docker compose --profile pgvector up -d` and set `VectorStore__Provider=PgVector`. The adapter auto-provisions the `vector` extension, tables, HNSW cosine index, and GIN full-text index.

Both Qdrant and PgVector default to **768 dimensions** to match Ollama's `nomic-embed-text` model.

## Seeding Sample Documents

Run `.\scripts\seed-sample-docs.ps1` once `Rag.Api` is running to upload the sample knowledge base documents and verify retrieval quality using `tools/Rag.Eval`.
