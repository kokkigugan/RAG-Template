using Microsoft.Extensions.Options;

namespace Rag.Providers.OpenAI;

public sealed class OpenAiOptionsValidator : IValidateOptions<OpenAiOptions>
{
    public ValidateOptionsResult Validate(string? name, OpenAiOptions options)
    {
        var errors = new List<string>();

        if (string.IsNullOrWhiteSpace(options.Endpoint) && string.IsNullOrWhiteSpace(options.ApiKey))
        {
            errors.Add("OpenAI:ApiKey is required when using the standard OpenAI API (or set OpenAI:Endpoint for a local OpenAI-compatible server).");
        }

        if (!string.IsNullOrWhiteSpace(options.Endpoint) && !Uri.TryCreate(options.Endpoint, UriKind.Absolute, out _))
        {
            errors.Add("OpenAI:Endpoint must be a valid absolute URL when specified.");
        }

        if (string.IsNullOrWhiteSpace(options.ChatModel))
        {
            errors.Add("OpenAI:ChatModel is required.");
        }

        if (string.IsNullOrWhiteSpace(options.EmbeddingModel))
        {
            errors.Add("OpenAI:EmbeddingModel is required.");
        }

        if (options.EmbeddingDimensions is <= 0)
        {
            errors.Add("OpenAI:EmbeddingDimensions must be a positive integer when specified.");
        }

        return errors.Count > 0 ? ValidateOptionsResult.Fail(errors) : ValidateOptionsResult.Success;
    }
}
