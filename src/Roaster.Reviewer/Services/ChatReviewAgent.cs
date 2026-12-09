/// <summary>
/// Author: Pritom Purkayasta
//  Copyright (c) Pritom Purkayasta All rights reserved.
//  FREE TO USE TO CONNECT THE WORLD
/// </summary>
using Microsoft.Extensions.AI;
using Microsoft.Extensions.Logging;
using Roaster.Reviewer.Abstractions;
using Roaster.Reviewer.Models;

namespace Roaster.Reviewer.Services;

// One system prompt, one chat round-trip, parsed into a ReviewerResult.
internal sealed class ChatReviewAgent(
    string name,
    string systemPrompt,
    IChatClient chat,
    ChatOptions options,
    ILogger logger) : IReviewAgent
{
    private static readonly ChatResponseFormat ResponseSchema = ChatResponseFormat.ForJsonSchema<AiReviewResponse>();

    public string Name => name;

    public async Task<ReviewerResult> ReviewAsync(string userMessage, CancellationToken ct = default)
    {
        // Ollama constrains the output to this schema; the parser's fallbacks still cover
        // truncated or off-schema responses.
        var reviewOptions = options.Clone();
        reviewOptions.ResponseFormat = ResponseSchema;

        var response = await chat.GetResponseAsync(
            [new(ChatRole.System, systemPrompt), new(ChatRole.User, userMessage)], reviewOptions, ct);
        var raw = response.Text;

        logger.LogInformation("Agent {Agent} response received, raw length {Length} chars", name, raw.Length);

        return ReviewResponseParser.Parse(raw, logger);
    }
}
