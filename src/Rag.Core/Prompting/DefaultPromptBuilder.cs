using System.Text;
using Microsoft.Extensions.AI;
using Rag.Core.Chunking;
using Rag.Core.Models;
using Rag.Core.Options;

namespace Rag.Core.Prompting;

public sealed class DefaultPromptBuilder
{
    private readonly RagOptions _options;

    public DefaultPromptBuilder(RagOptions options)
    {
        _options = options;
    }

    public (IReadOnlyList<ChatMessage> Messages, IReadOnlyList<Citation> Citations, int ContextTokensEstimate) Build(
        RagQuery query,
        IReadOnlyList<SearchResult> results)
    {
        var systemPrompt = string.IsNullOrWhiteSpace(query.SystemPromptOverride)
            ? _options.Prompting.SystemPrompt
            : query.SystemPromptOverride;

        var citations = new List<Citation>();
        var contextBuilder = new StringBuilder();
        var maxTokens = _options.Retrieval.MaxContextTokens;
        var usedTokens = 0;

        for (var i = 0; i < results.Count; i++)
        {
            var r = results[i];
            var chunkTokens = r.Chunk.EstimatedTokens > 0
                ? r.Chunk.EstimatedTokens
                : RecursiveCharacterChunker.EstimateTokens(r.Chunk.Content);

            if (citations.Count > 0 && usedTokens + chunkTokens > maxTokens)
            {
                break;
            }

            var index = citations.Count + 1;
            usedTokens += chunkTokens;

            var headerParts = new List<string> { $"title=\"{EscapeAttr(r.Chunk.DocumentTitle)}\"", $"source=\"{EscapeAttr(r.Chunk.Source)}\"" };
            if (r.Chunk.PageNumber.HasValue)
            {
                headerParts.Add($"page=\"{r.Chunk.PageNumber}\"");
            }
            if (!string.IsNullOrWhiteSpace(r.Chunk.HeadingPath))
            {
                headerParts.Add($"section=\"{EscapeAttr(r.Chunk.HeadingPath)}\"");
            }

            contextBuilder.AppendLine($"[{index}] <source {string.Join(' ', headerParts)}>");
            contextBuilder.AppendLine(r.Chunk.Content);
            contextBuilder.AppendLine("</source>");
            contextBuilder.AppendLine();

            var snippet = BuildSnippet(r.Chunk.Content, _options.Prompting.MaxSnippetLength);
            citations.Add(new Citation
            {
                Index = index,
                ChunkId = r.Chunk.Id,
                DocumentId = r.Chunk.DocumentId,
                DocumentTitle = r.Chunk.DocumentTitle,
                Source = r.Chunk.Source,
                PageNumber = r.Chunk.PageNumber,
                HeadingPath = r.Chunk.HeadingPath,
                Snippet = snippet,
                Score = r.Score,
                Mode = r.Mode
            });
        }

        var messages = new List<ChatMessage>
        {
            new(ChatRole.System, systemPrompt)
        };

        if (query.History is { Count: > 0 })
        {
            foreach (var turn in query.History.TakeLast(8))
            {
                var role = turn.Role.Equals("assistant", StringComparison.OrdinalIgnoreCase)
                    ? ChatRole.Assistant
                    : ChatRole.User;
                messages.Add(new ChatMessage(role, turn.Content));
            }
        }

        var userPrompt = citations.Count > 0
            ? $"""
               <context>
               {contextBuilder.ToString().TrimEnd()}
               </context>

               Question: {query.Question}
               """
            : $"""
               <context>
               (No relevant documents were found in the knowledge base.)
               </context>

               Question: {query.Question}
               """;

        messages.Add(new ChatMessage(ChatRole.User, userPrompt));
        return (messages, citations, usedTokens);
    }

    private static string BuildSnippet(string content, int maxLength)
    {
        var singleLine = content.Replace('\n', ' ').Replace('\r', ' ').Trim();
        while (singleLine.Contains("  ", StringComparison.Ordinal))
        {
            singleLine = singleLine.Replace("  ", " ", StringComparison.Ordinal);
        }

        return singleLine.Length <= maxLength
            ? singleLine
            : singleLine[..maxLength].TrimEnd() + "...";
    }

    private static string EscapeAttr(string value) =>
        value.Replace("\"", "'", StringComparison.Ordinal);
}
