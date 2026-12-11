/// <summary>
/// Author: Pritom Purkayasta
//  Copyright (c) Pritom Purkayasta All rights reserved.
//  FREE TO USE TO CONNECT THE WORLD
/// </summary>
using System.Text;
using Microsoft.Extensions.AI;
using Microsoft.Extensions.Logging;
using Roaster.Reviewer.Abstractions;
using Roaster.Reviewer.Models;
using Roaster.Reviewer.Options;
using Roaster.Reviewer.Prompts;

namespace Roaster.Reviewer.Services;

public sealed class AiReviewService(
    IReadOnlyList<IReviewAgent> agents,
    IChatClient chat,
    ChatOptions replyOptions,
    OllamaOptions ollama,
    ILogger<AiReviewService> logger) : IAiReviewService
{

    public async Task<ReviewerResult> ReviewCodeAsync(IReadOnlyList<CodeFileInput> files, CancellationToken ct = default)
    {
        var totalLength = files.Sum(f => f.Content.Length);
        logger.LogInformation("Starting AI code review, {AgentCount} agent(s), {FileCount} file(s), total {Length} chars",
            agents.Count, files.Count, totalLength);

        var userMessage = BuildUserMessage(files);
        var languages = files.Select(f => f.Language).ToList();

        // Run each specialised agent sequentially and tag its comments with the agent name.
        var comments = new List<AiLineComment>();
        var summaries = new List<string>();
        var agentResults = new List<AgentReviewResult>();
        var anySucceeded = false;
        AiServiceException? lastCallError = null;

        foreach (var agent in agents)
        {
            // Each agent gets language-specific guidance for its own concern (bug sources,
            // vulnerabilities, or quality idioms) for the languages in this submission.
            var guide = LanguageGuide.ForAgent(agent.Name, languages);
            var message = guide.Length > 0 ? $"{userMessage}\n\n{guide}" : userMessage;

            ReviewerResult result;
            try
            {
                result = await agent.ReviewAsync(message, ct);
            }
            catch (Exception ex) when (!ct.IsCancellationRequested)
            {
                var error = AiServiceException.From(agent.Name, ex, ollama);

                // A missing model or a bad request fails the same way for every agent, so stop now.
                if (!error.IsTransient) throw error;

                // The stack trace is logged once, by whoever gives up on the review.
                logger.LogWarning("Agent {Agent} failed: {Error}", agent.Name, error.Message);
                agentResults.Add(new AgentReviewResult(agent.Name, ReviewStatus.Failed, error.Message, 0));
                lastCallError = error;
                continue;
            }

            // Record every agent's outcome (success or failure) so the Consumer can log
            // one event per agent with its own summary.
            agentResults.Add(new AgentReviewResult(agent.Name, result.Status, result.Summary, result.LineComments.Count));

            if (result.Status is not ReviewStatus.Success)
            {
                logger.LogWarning("Agent {Agent} failed to produce a parseable review", agent.Name);
                continue;
            }

            anySucceeded = true;
            comments.AddRange(result.LineComments.Select(c => Tag(agent.Name, c)));
            if (!string.IsNullOrWhiteSpace(result.Summary))
                summaries.Add($"[{agent.Name}] {result.Summary}");

            logger.LogInformation("Agent {Agent} produced {CommentCount} comment(s)", agent.Name, result.LineComments.Count);
        }

        if (!anySucceeded)
        {
            // At least one agent could not reach the AI: throw so the review is retried.
            if (lastCallError is not null) throw lastCallError;

            logger.LogError("All {AgentCount} review agents failed to produce a parseable review", agents.Count);
            return new ReviewerResult(ReviewStatus.Failed, []) { AgentResults = agentResults };
        }

        logger.LogInformation("AI review merged: {CommentCount} line comments from {AgentCount} agent(s)",
            comments.Count, agents.Count);

        return new ReviewerResult(ReviewStatus.Success, comments, string.Join("\n", summaries)) { AgentResults = agentResults };
    }

    // Prefix the comment with its source agent so the origin survives downstream
    // merging (CodeReviewService groups by file+line and joins comment text).
    private static AiLineComment Tag(string agentName, AiLineComment lineComment)
        => string.IsNullOrWhiteSpace(lineComment.Comment) ? lineComment : lineComment with { Comment = $"[{agentName}] {lineComment.Comment}" };

    public async Task<string> ReplyToThreadAsync(
        string code,
        string originalComment,
        IList<AiChatMessage> history,
        string userMessage,
        CancellationToken ct = default)
    {
        logger.LogInformation("Starting AI thread reply, {HistoryCount} prior messages in history", history.Count);

        List<ChatMessage> messages =
        [
            new(ChatRole.System, PromptLoader.Replier),
            new(ChatRole.User, $"Code:\n{code}\n\nOriginal comment: {originalComment}"),
            new(ChatRole.Assistant, originalComment),
            .. history.Select(m => new ChatMessage(m.Role == "user" ? ChatRole.User : ChatRole.Assistant, m.Content)),
            new(ChatRole.User, userMessage),
        ];

        ChatResponse response;
        try
        {
            response = await chat.GetResponseAsync(messages, replyOptions, ct);
        }
        catch (Exception ex) when (!ct.IsCancellationRequested)
        {
            throw AiServiceException.From("Reply", ex, ollama);
        }
        var reply = response.Text;

        logger.LogInformation("AI thread reply received, length {Length} chars", reply.Length);
        return reply;
    }

    private static string BuildUserMessage(IReadOnlyList<CodeFileInput> files)
    {
        var sb = new StringBuilder();

        // When several files are submitted they belong to one change set and may
        // reference each other. List them up front so the model reviews them as a
        // connected whole and can flag cross-file issues.
        if (files.Count > 1)
        {
            sb.AppendLine($"This submission contains {files.Count} files that belong together and may reference each other (calls, imports, shared types, data flow). Review them as one connected codebase, not in isolation.");
            sb.AppendLine();
            sb.AppendLine("Files in this submission:");
            foreach (var file in files)
                sb.AppendLine($"- {file.FileName} ({file.Language})");
            sb.AppendLine();
        }

        foreach (var file in files)
        {
            sb.AppendLine($"=== File: {file.FileName} ({file.Language}) ===");
            var lines = file.Content.Split('\n');
            for (var i = 0; i < lines.Length; i++)
                sb.AppendLine($"{i + 1,4} | {lines[i].TrimEnd('\r')}");
            sb.AppendLine();
        }
        return sb.ToString();
    }
}
