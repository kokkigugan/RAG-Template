namespace Rag.Providers.OpenAI;

/// <summary>
/// Options for OpenAI or any OpenAI-compatible local server (LM Studio, vLLM, llama.cpp server).
/// </summary>
public sealed class OpenAiOptions
{
    public const string SectionName = "OpenAI";

    /// <summary>API key (use a dummy value like "local" for LM Studio / vLLM servers that do not require auth).</summary>
    public string? ApiKey { get; set; }

    /// <summary>Optional custom base URL for OpenAI-compatible local servers (e.g., http://localhost:1234/v1).</summary>
    public string? Endpoint { get; set; }

    /// <summary>Chat model identifier.</summary>
    public string ChatModel { get; set; } = "gpt-4o-mini";

    /// <summary>Embedding model identifier.</summary>
    public string EmbeddingModel { get; set; } = "text-embedding-3-small";

    /// <summary>Optional embedding dimension override (leave null if your local model uses fixed dimensions).</summary>
    public int? EmbeddingDimensions { get; set; }

    /// <summary>Enable sensitive OpenTelemetry data capture (disabled by default for privacy).</summary>
    public bool EnableSensitiveTelemetry { get; set; }
}
