# Evaluation Playbook

Never change chunking, embedding models, prompts, or retrieval parameters blindly. Run `Rag.Eval` against a curated golden dataset before and after each change.

## Dataset Format

```json
[
  {
    "id": "eval-001",
    "question": "How does hybrid retrieval combine vector and keyword search?",
    "expectedSources": ["rag-architecture.md"],
    "expectedTerms": ["reciprocal rank fusion", "rrf", "bm25"],
    "topK": 5
  }
]
```

## Running Evaluations

Retrieval-only (fast, no chat completion tokens spent):

```powershell
dotnet run --project tools/Rag.Eval -- `
    --api http://localhost:5080 `
    --dataset tools/Rag.Eval/Datasets/sample-eval.json `
    --retrieval-only `
    --out eval-retrieval.json
```

End-to-end (measures answer term grounding + inline citation rate + full latency):

```powershell
dotnet run --project tools/Rag.Eval -- `
    --api http://localhost:5080 `
    --dataset tools/Rag.Eval/Datasets/sample-eval.json `
    --out eval-e2e.json
```

## Metrics Guide

- **HitRate@K**: Fraction of questions where at least one expected source appears in top K. Target **≥ 90%**.
- **Mean Recall@K**: Fraction of all expected sources recovered in top K.
- **MRR (Mean Reciprocal Rank)**: Rewards placing the right document at rank #1 rather than rank #5.
- **Term Coverage**: Checks whether required domain facts appear in retrieved chunks (or final answer).
- **Citation Rate**: Fraction of end-to-end answers that include inline `[n]` source citations.
- **Latency p50 / p95**: Track regression after enabling query rewriting or increasing `TopK`.
