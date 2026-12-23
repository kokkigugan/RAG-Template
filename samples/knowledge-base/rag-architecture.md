# .NET RAG Reference Architecture

This starter kit implements a production-oriented Retrieval-Augmented Generation (RAG) architecture built on **.NET 11** and **Microsoft.Extensions.AI**.

## Ingestion Pipeline

1. **Parsing**: Pluggable `IDocumentParser` implementations support plain text, Markdown, HTML, PDF (via PdfPig), and DOCX (via OpenXML).
2. **Chunking**: `RecursiveCharacterChunker` splits Markdown documents by heading hierarchy (preserving section breadcrumbs) and falls back recursively across paragraphs, lines, sentences, words, and characters with configurable overlap.
3. **Deduplication**: Each document receives a deterministic ID and a SHA-256 content hash. Re-ingesting unchanged content skips embedding API calls automatically.
4. **Batched Embeddings**: Chunks are embedded in configurable batches (`Rag:EmbeddingBatchSize`) via `IEmbeddingGenerator<string, Embedding<float>>`.
5. **Storage**: Chunks and vectors are written through `IVectorStore`, with built-in adapters for **InMemory** (with optional JSON snapshot persistence), **Qdrant**, and **PostgreSQL (pgvector)**.

## Retrieval & Grounding Pipeline

1. **Query Rewriting**: For multi-turn conversations, `LlmQueryRewriter` turns follow-up questions with pronouns into standalone search queries.
2. **Hybrid Search**: Dense vector cosine similarity runs alongside sparse keyword search (BM25-style scoring in InMemory/Qdrant, native `tsvector` GIN full-text search in PostgreSQL).
3. **Reciprocal Rank Fusion (RRF)**: Vector and keyword result lists are merged with configurable RRF rank constant (`k = 60`), boosting chunks that match both semantic intent and exact terms.
4. **MMR Diversity Reranking**: Maximal Marginal Relevance selects chunks balancing relevance and diversity so overlapping passages do not crowd out distinct facts.
5. **Prompt Grounding & Citations**: Retrieved chunks are wrapped in `<context>` tags as untrusted reference data with numbered sources `[1]`, `[2]`, etc. The system prompt instructs the model to cite inline and refuse when context is insufficient.

## Observability

`RagTelemetry` exposes an OpenTelemetry-compatible `ActivitySource` and `Meter` (`Rag.Core`) tracking ingested documents, chunks, query counts, retrieval latency, generation latency, and retrieved chunk counts.
