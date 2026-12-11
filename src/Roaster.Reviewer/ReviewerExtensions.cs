/// <summary>
/// Author: Pritom Purkayasta
//  Copyright (c) Pritom Purkayasta All rights reserved.
//  FREE TO USE TO CONNECT THE WORLD
/// </summary>
using Microsoft.Extensions.AI;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using OllamaSharp;
using OllamaSharp.Models;
using Roaster.Reviewer.Abstractions;
using Roaster.Reviewer.Options;
using Roaster.Reviewer.Prompts;
using Roaster.Reviewer.Services;

namespace Roaster.Reviewer;

public static class ReviewerExtensions
{
    public static IServiceCollection AddAiReviewer(this IServiceCollection services)
    {
        services.AddSingleton<IAiReviewService>(sp =>
        {
            var opts = sp.GetRequiredService<IOptions<OllamaOptions>>().Value;
            var loggerFactory = sp.GetRequiredService<ILoggerFactory>();
            // OllamaErrorHandler keeps Ollama's error text, which OllamaSharp would drop.
            var http = new HttpClient(new OllamaErrorHandler { InnerHandler = new HttpClientHandler() })
            {
                BaseAddress = new Uri(opts.Endpoint)
            };
            IChatClient chat = new OllamaApiClient(http, opts.ModelId);
            var agentLogger = loggerFactory.CreateLogger<ChatReviewAgent>();

            var chatOptions = new ChatOptions
            {
                Temperature     = (float)opts.Temperature,
                MaxOutputTokens = opts.MaxOutputTokens,
            };
            chatOptions.AddOllamaOption(OllamaOption.NumCtx, opts.ContextLength);

            IReadOnlyList<IReviewAgent> agents =
            [
                new ChatReviewAgent("Security", PromptLoader.Security, chat, chatOptions, agentLogger),
                new ChatReviewAgent("Bug", PromptLoader.Bug, chat, chatOptions, agentLogger),
                new ChatReviewAgent("Syntax", PromptLoader.Syntax, chat, chatOptions, agentLogger),
            ];

            return new AiReviewService(agents, chat, chatOptions, opts, loggerFactory.CreateLogger<AiReviewService>());
        });
        return services;
    }
}
