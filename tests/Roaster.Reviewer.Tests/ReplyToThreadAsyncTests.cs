/// <summary>
/// Author: Pritom Purkayasta
//  Copyright (c) Pritom Purkayasta All rights reserved.
//  FREE TO USE TO CONNECT THE WORLD
/// </summary>
using FluentAssertions;
using Microsoft.Extensions.AI;
using Microsoft.Extensions.Logging.Abstractions;
using Moq;
using Roaster.Reviewer.Models;
using Roaster.Reviewer.Services;

namespace Roaster.Reviewer.Tests;

public sealed class ReplyToThreadAsyncTests
{
    private List<ChatMessage> _messages = [];
    private ChatOptions? _options;

    private AiReviewService BuildService(ChatOptions? replyOptions = null)
    {
        var mock = new Mock<IChatClient>();
        mock.Setup(c => c.GetResponseAsync(
                It.IsAny<IEnumerable<ChatMessage>>(), It.IsAny<ChatOptions?>(), It.IsAny<CancellationToken>()))
            .Callback<IEnumerable<ChatMessage>, ChatOptions?, CancellationToken>(
                (m, o, _) => (_messages, _options) = ([.. m], o))
            .ReturnsAsync(new ChatResponse(new ChatMessage(ChatRole.Assistant, "reply")));

        return new AiReviewService([], mock.Object, replyOptions ?? new ChatOptions(), TestOllama.Options, NullLogger<AiReviewService>.Instance);
    }

    [Fact]
    public async Task HistoryIsReplayedInChronologicalOrder()
    {
        var history = new List<AiChatMessage>
        {
            new("user",      "first user message"),
            new("assistant", "first ai reply"),
            new("user",      "second user message"),
        };

        await BuildService().ReplyToThreadAsync("code", "orig comment", history, "latest user message");

        _messages.TakeLast(4).Select(m => m.Text).Should().Equal(
            "first user message", "first ai reply", "second user message", "latest user message");
        _messages.Last().Role.Should().Be(ChatRole.User);
    }

    [Fact]
    public async Task SystemPromptComesFirst()
    {
        await BuildService().ReplyToThreadAsync("code", "comment", [], "new message");

        _messages.First().Role.Should().Be(ChatRole.System);
    }

    [Fact]
    public async Task UserMessagesMappedToUserRole()
    {
        var history = new List<AiChatMessage> { new("user", "user says hi") };

        await BuildService().ReplyToThreadAsync("code", "comment", history, "new message");

        _messages.Should().Contain(m => m.Role == ChatRole.User && m.Text == "user says hi");
    }

    [Fact]
    public async Task AiMessagesMappedToAssistantRole()
    {
        var history = new List<AiChatMessage> { new("assistant", "ai said this") };

        await BuildService().ReplyToThreadAsync("code", "comment", history, "new message");

        _messages.Should().Contain(m => m.Role == ChatRole.Assistant && m.Text == "ai said this");
    }

    [Fact]
    public async Task ConfiguredOptionsAreSent()
    {
        var options = new ChatOptions { Temperature = 0.7f };

        await BuildService(options).ReplyToThreadAsync("code", "comment", [], "new message");

        _options.Should().BeSameAs(options);
    }

    [Fact]
    public async Task ReturnsModelText()
    {
        var reply = await BuildService().ReplyToThreadAsync("code", "comment", [], "new message");

        reply.Should().Be("reply");
    }
}
