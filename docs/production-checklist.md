# Production Readiness Checklist

Use this checklist when promoting a local RAG service scaffolded from this template to production or shared team environments:

## Security & Privacy
- [ ] Add authentication & authorization (JWT Bearer / OIDC) to `Rag.Api` endpoints.
- [ ] Derive `tenantId` from the authenticated user's claims — **never trust raw `tenantId` from request payloads** in multi-tenant apps.
- [ ] Keep Ollama / local inference servers bound to private networks or localhost (do not expose `:11434` publicly without an auth gateway).
- [ ] Restrict `Cors:AllowedOrigins` to exact production web origins.
- [ ] Keep `Ollama:EnableSensitiveTelemetry` / `OpenAI:EnableSensitiveTelemetry` set to `false` unless explicitly approved for prompt logging.
- [ ] Validate uploaded file sizes, extensions, and scan untrusted uploads if exposed publicly.

## Grounding & Prompt Injection Defense
- [ ] Keep document context fenced inside `<context>` XML tags (built into `DefaultPromptBuilder`).
- [ ] Maintain golden evaluation datasets in CI using `tools/Rag.Eval --retrieval-only`.
- [ ] Set a minimum score threshold (`Rag:Retrieval:DefaultMinScore`) calibrated on your corpus to reduce low-relevance noise.

## Reliability, Vector Dimensions & Observability
- [ ] Switch `VectorStore:Provider` from `InMemory` to `Qdrant` or `PgVector`.
- [ ] Ensure `VectorDimensions` matches your embedding model (e.g., `768` for `nomic-embed-text`, `1024` for `mxbai-embed-large`, `384` for `all-minilm`).
- [ ] Wire an OpenTelemetry exporter (OTLP / Prometheus) to `RagTelemetry.ActivitySourceName` and `RagTelemetry.MeterName` (`"Rag.Core"`).
- [ ] Configure container liveness (`/health/live`) and readiness (`/health/ready`) probes.

## Local Inference Performance & Cost
- [ ] Keep `skipIfUnchanged: true` enabled during re-ingestion (SHA-256 deduplication skips redundant embedding calls).
- [ ] Enable GPU acceleration in Ollama / Docker for low-latency streaming chat and bulk document ingestion.
- [ ] Tune `Rag:Chunking:MaxChunkCharacters`, `DefaultTopK`, and `MaxContextTokens` to fit your local model's context window.
- [ ] Consider setting `Rag:EnableQueryRewriting` to `false` on CPU-only machines to cut per-turn latency in half.
