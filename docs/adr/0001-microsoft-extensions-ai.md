# ADR-0001: Standardize on `Microsoft.Extensions.AI`

- **Status**: Accepted
- **Date**: 2026-12

## Context
Teams building RAG services in .NET often couple business logic directly to a single inference SDK, making local-first development, testing, observability, middleware, and provider switching costly.

## Decision
`Rag.Core` depends solely on `IChatClient` and `IEmbeddingGenerator<string, Embedding<float>>` from `Microsoft.Extensions.AI`. `Rag.Providers.Ollama` (`OllamaSharp`) provides the default zero-key local LLM implementation, while `Rag.Providers.OpenAI` optionally supports OpenAI-compatible servers (LM Studio, vLLM, llama.cpp server) behind the same abstractions with logging and OpenTelemetry middleware.

## Consequences
- Full local execution with Ollama and zero cloud dependencies or API keys.
- Unit and integration tests run with lightweight in-memory fakes — no running LLM required.
- Teams can swap models or layer caching/rate-limiting middleware using standard `.AsBuilder().Use*()` composition.
