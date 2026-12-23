using Microsoft.Extensions.AI;
using Microsoft.Extensions.Logging;
using Rag.Core.Abstractions;
using Rag.Core.Models;

namespace Rag.Core.Pipeline;

/// <summary>
/// Rewrites follow-up questions in multi-turn conversations into standalone retrieval queries.
/// Falls back cleanly to the original question on single-turn conversations or rewrite errors.
/// </summary>
public sealed class LlmQueryRewriter : IQueryRewriter
{
    private readonly IChatClient _chatClient;
    private readonly ILogger<LlmQueryRewriter> _logger;

    public LlmQueryRewriter(IChatClient chatClient, ILogger<LlmQueryRewriter> logger)
    {
        _chatClient = chatClient;
        _logger = logger;
    }

    public async Task<string> RewriteAsync(
        string question,
        IReadOnlyList<ConversationTurn>? history,
        CancellationToken cancellationToken = default)
    {
        if (history is null || history.Count == 0)
        {
            return question;
        }

        try
        {
            var recentHistory = string.Join("\n", history.TakeLast(6).Select(t => $"{t.Role}: {t.Content}"));
            var messages = new List<ChatMessage>
            {
                new(ChatRole.System, "Rewrite the user's latest question into a concise standalone search query using the conversation history. Resolve pronouns and references. Output ONLY the rewritten query with no quotes or explanation."),
                new(ChatRole.User, $"Conversation:\n{recentHistory}\n\nLatest question: {question}")
            };

            var response = await _chatClient.GetResponseAsync(messages, new ChatOptions { Temperature = 0f, MaxOutputTokens = 128 }, cancellationToken);
            var rewritten = response.Text?.Trim();
            return string.IsNullOrWhiteSpace(rewritten) ? question : rewritten;
        }
        catch (Exception ex)
        {
            _logger.LogWarning(ex, "Query rewrite failed; falling back to original question.");
            return question;
        }
    }
}
