# Documentation Hub

- [Getting Started](getting-started.md) — Local Ollama setup, LM Studio / vLLM / OpenAI-compatible servers, and Docker Compose profiles
- [Architecture Overview](architecture.md) — Ingestion and query flows, component boundaries, and telemetry
- [Vector Store Guide](vector-store-guide.md) — Choosing between InMemory, Qdrant, and PgVector, plus writing a custom `IVectorStore`
- [Evaluation Playbook](evaluation-playbook.md) — Using `Rag.Eval` to prevent retrieval and grounding regressions
- [Production Checklist](production-checklist.md) — Security, prompt-injection defense, multi-tenancy, observability, and local inference tuning
- Architecture Decision Records (ADRs):
  - [ADR-0001: Standardize on `Microsoft.Extensions.AI`](adr/0001-microsoft-extensions-ai.md)
  - [ADR-0002: Pluggable `IVectorStore` Abstraction](adr/0002-pluggable-vector-store-abstraction.md)
