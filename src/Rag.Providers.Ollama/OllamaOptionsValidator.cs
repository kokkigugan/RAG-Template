using Microsoft.Extensions.Options;

namespace Rag.Providers.Ollama;

public sealed class OllamaOptionsValidator : IValidateOptions<OllamaOptions>
{
    public ValidateOptionsResult Validate(string? name, OllamaOptions options)
    {
        var errors = new List<string>();

        if (string.IsNullOrWhiteSpace(options.Endpoint) || !Uri.TryCreate(options.Endpoint, UriKind.Absolute, out _))
        {
            errors.Add("Ollama:Endpoint must be a valid absolute URL (e.g., http://localhost:11434).");
        }

        if (string.IsNullOrWhiteSpace(options.ChatModel))
        {
            errors.Add("Ollama:ChatModel is required.");
        }

        if (string.IsNullOrWhiteSpace(options.EmbeddingModel))
        {
            errors.Add("Ollama:EmbeddingModel is required.");
        }

        if (options.RequestTimeoutSeconds <= 0)
        {
            errors.Add("Ollama:RequestTimeoutSeconds must be a positive integer.");
        }

        return errors.Count > 0 ? ValidateOptionsResult.Fail(errors) : ValidateOptionsResult.Success;
    }
}
