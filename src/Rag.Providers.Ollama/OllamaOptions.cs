namespace Rag.Providers.Ollama;

public sealed class OllamaOptions
{
    public const string SectionName = "Ollama";

    /// <summary>Base URL of the local Ollama server.</summary>
    public string Endpoint { get; set; } = "http://localhost:11434";

    /// <summary>Chat model tag pulled in Ollama (e.g., llama3.2, qwen2.5, mistral, phi4-mini).</summary>
    public string ChatModel { get; set; } = "llama3.2";

    /// <summary>Embedding model tag pulled in Ollama (e.g., nomic-embed-text, mxbai-embed-large, all-minilm).</summary>
    public string EmbeddingModel { get; set; } = "nomic-embed-text";

    /// <summary>HTTP request timeout in seconds for local model inference.</summary>
    public int RequestTimeoutSeconds { get; set; } = 180;

    /// <summary>Enable sensitive OpenTelemetry data capture (disabled by default for privacy).</summary>
    public bool EnableSensitiveTelemetry { get; set; }
}
