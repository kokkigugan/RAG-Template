# Vector Store Guide

## Comparison Matrix

| Feature | InMemory | Qdrant | PostgreSQL (pgvector) |
| --- | --- | --- | --- |
| Setup | Zero dependencies | Docker / Qdrant Cloud | Docker / Managed Postgres |
| Persistence | Optional JSON snapshot | Native durable storage | Native transactional ACID |
| Vector Search | SIMD Cosine (`TensorPrimitives`) | HNSW (Cosine) | HNSW (`vector_cosine_ops`) |
| Keyword / Hybrid | Built-in BM25-style scorer | Text payload index + BM25 | Native `tsvector` + GIN |
| Metadata Filtering | Dictionary match | Indexed payload filter | JSONB `@>` containment + GIN |
| Best For | Local dev, CI, tests, small demos | High-scale semantic search | Teams already on Postgres |

## Implementing a Custom `IVectorStore`

Create a new project referencing `Rag.Core` and implement `Rag.Core.Abstractions.IVectorStore`:

1. `InitializeAsync` — Ensure index/collection/schema exists (idempotent).
2. `UpsertAsync` — Replace chunks for the document atomically (avoiding stale leftovers when re-ingesting).
3. `SearchVectorAsync` — Return top-`limit` chunks ordered by cosine similarity with `TenantId` and `MetadataFilters` applied **before** returning results.
4. `SearchKeywordAsync` — Return top-`limit` keyword matches (or return `[]` if lexical search isn't supported).
5. `GetDocumentAsync`, `ListDocumentsAsync`, `DeleteDocumentAsync` — Manage source documents respecting `tenantId`.
6. `HealthCheckAsync` — Lightweight connectivity check used by `/health/ready` and `/api/info`.

Register it via an extension method (`services.AddMyVectorStore(configuration)`) and add a case in `src/Rag.Api/Program.cs`.
