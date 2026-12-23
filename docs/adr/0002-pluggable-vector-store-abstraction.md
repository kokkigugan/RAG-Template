# ADR-0002: Pluggable `IVectorStore` Abstraction

- **Status**: Accepted
- **Date**: 2026-12

## Context
This template supports **InMemory** (for zero-setup local dev and CI), **Qdrant** (for dedicated high-scale vector workloads), and **PostgreSQL + pgvector** (for teams standardizing on Postgres). Preview connector packages evolve quickly and vary in hybrid search and tenant metadata semantics.

## Decision
Define a minimal, stable `IVectorStore` contract in `Rag.Core` covering initialization, atomic document upsert, dense vector search, lexical keyword search, document listing/retrieval/deletion, and health checks. Provide three stable, zero-preview reference implementations using official SDKs (`Qdrant.Client`, `Npgsql` + `Pgvector`, and built-in `TensorPrimitives`).

## Consequences
- Every vector store enforces consistent tenant isolation and metadata filtering semantics.
- Hybrid search (RRF) and MMR reranking live once in `Rag.Core` and work across all stores.
- No dependency on preview connector packages; upgrading storage SDKs stays isolated to a single adapter project.
