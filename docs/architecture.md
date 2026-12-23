# Architecture Overview

The solution separates pure RAG orchestration (`Rag.Core`) from AI provider adapters (`Rag.Providers.Ollama`, `Rag.Providers.OpenAI`), vector stores (`Rag.VectorStores.*`), and delivery surfaces (`Rag.Api`, `Rag.Web`, `Rag.Eval`).

## Ingestion Flow

```mermaid
flowchart LR
    U["Client / Blazor UI"] --> API["Rag.Api (/api/documents/*)"]
    API --> P["IDocumentParser (TXT/MD/HTML/PDF/DOCX)"]
    P --> H["SHA-256 Deduplication"]
    H --> C["RecursiveCharacterChunker (Heading-aware)"]
    C --> E["IEmbeddingGenerator (Ollama / Local)"]
    E --> VS["IVectorStore (InMemory / Qdrant / PgVector)"]
```

## Query & Streaming Flow

```mermaid
flowchart TD
    Q["User Question + History"] --> RW["LlmQueryRewriter"]
    RW --> EMB["Embed Query"]
    RW --> KW["Keyword / FTS Search"]
    EMB --> VEC["Vector Cosine Search"]
    VEC --> RRF["Reciprocal Rank Fusion (RRF)"]
    KW --> RRF
    RRF --> MMR["MMR Diversity Reranker"]
    MMR --> PB["DefaultPromptBuilder (Token Budget + XML Context Fence)"]
    PB --> LLM["IChatClient (Ollama Streaming SSE)"]
    LLM --> UI["Citations + Answer Deltas + Metrics"]
```

## Project Responsibilities

| Project | Role |
| --- | --- |
| `Rag.Core` | Vendor-free models, abstractions, parsers, chunker, hybrid RRF, MMR reranker, prompt builder, pipeline, telemetry |
| `Rag.Providers.Ollama` | Default local LLM adapter (`OllamaSharp`) for chat + embeddings with zero API key required |
| `Rag.Providers.OpenAI` | Optional OpenAI / OpenAI-compatible local server adapter (LM Studio, vLLM, llama.cpp server) |
| `Rag.VectorStores.InMemory` | Zero-setup default store with cosine similarity, BM25-like lexical scoring, and JSON snapshot persistence |
| `Rag.VectorStores.Qdrant` | Production gRPC Qdrant adapter with payload indexes for tenant isolation and document deletion |
| `Rag.VectorStores.PgVector` | Production PostgreSQL adapter with HNSW cosine index, JSONB filtering, and `tsvector` full-text search |
| `Rag.Api` | Minimal API host exposing REST & SSE endpoints, OpenAPI schema, rate limiting, CORS, and health probes |
| `Rag.Web` | Blazor Interactive Server UI for streaming chat, document ingestion, and retrieval inspection |
| `Rag.Eval` | CLI harness reporting HitRate@K, Recall@K, MRR, term coverage, citation rate, and latency percentiles |
