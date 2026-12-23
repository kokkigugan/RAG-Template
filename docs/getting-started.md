# Getting Started

## Prerequisites

- **.NET 11 SDK** (`11.0.x`)
- **Ollama** installed locally (or run via Docker Compose `--profile ollama`)
- Optional: **Docker Desktop** (for Qdrant, PostgreSQL/pgvector, or containerized Ollama)

## 1. Local LLM with Ollama + InMemory (Default)

Pull a chat model and an embedding model (one time):

```powershell
ollama pull llama3.2
ollama pull nomic-embed-text
```

> Tip: Other strong local choices include `qwen2.5:7b`, `phi4-mini`, or `mistral` for chat, and `mxbai-embed-large` (1024 dims) or `all-minilm` (384 dims) for embeddings. If you change the embedding model dimension size, update `Qdrant:VectorDimensions` / `PgVector:VectorDimensions` to match.

Start the API and Blazor Web UI:

```powershell
dotnet run --project src/Rag.Api
```

In a second terminal:

```powershell
dotnet run --project src/Rag.Web
```

Open `http://localhost:5090`.

## 2. Run Ollama via Docker Compose

```powershell
docker compose --profile ollama up -d
docker compose exec ollama ollama pull llama3.2
docker compose exec ollama ollama pull nomic-embed-text
```

## 3. Use LM Studio, vLLM, or llama.cpp Server (OpenAI-Compatible)

```powershell
$env:AI__Provider = "OpenAI"
$env:OpenAI__Endpoint = "http://localhost:1234/v1"
$env:OpenAI__ApiKey = "local-no-key"
$env:OpenAI__ChatModel = "your-loaded-chat-model"
$env:OpenAI__EmbeddingModel = "your-loaded-embedding-model"
```

## 4. Enable Qdrant

```powershell
docker compose --profile qdrant up -d
$env:VectorStore__Provider = "Qdrant"
dotnet run --project src/Rag.Api
```

## 5. Enable PostgreSQL (pgvector)

```powershell
docker compose --profile pgvector up -d
$env:VectorStore__Provider = "PgVector"
dotnet run --project src/Rag.Api
```

Schema, `vector` extension, HNSW cosine index, and `tsvector` GIN full-text index are created automatically on first initialization (defaulting to **768 dims** to match `nomic-embed-text`).
