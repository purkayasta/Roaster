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

public sealed class ChatReviewAgentTests
{
    private List<ChatMessage> _messages = [];
    private ChatOptions? _options;

    private ChatReviewAgent BuildAgent(string response, ChatOptions options)
    {
        var mock = new Mock<IChatClient>();
        mock.Setup(c => c.GetResponseAsync(
                It.IsAny<IEnumerable<ChatMessage>>(), It.IsAny<ChatOptions?>(), It.IsAny<CancellationToken>()))
            .Callback<IEnumerable<ChatMessage>, ChatOptions?, CancellationToken>(
                (m, o, _) => (_messages, _options) = ([.. m], o))
            .ReturnsAsync(new ChatResponse(new ChatMessage(ChatRole.Assistant, response)));

        return new ChatReviewAgent("Bug", "system prompt", mock.Object, options, NullLogger.Instance);
    }

    [Fact]
    public async Task SendsSystemPromptThenCode()
    {
        await BuildAgent("{}", new ChatOptions()).ReviewAsync("the code");

        _messages.Select(m => (m.Role, m.Text)).Should().Equal(
            (ChatRole.System, "system prompt"), (ChatRole.User, "the code"));
    }

    [Fact]
    public async Task RequestsJsonSchema_AndKeepsConfiguredSettings()
    {
        var options = new ChatOptions { Temperature = 0.7f };

        await BuildAgent("{}", options).ReviewAsync("the code");

        _options!.Temperature.Should().Be(0.7f);
        _options.ResponseFormat.Should().BeOfType<ChatResponseFormatJson>()
            .Which.Schema!.Value.GetRawText().Should().Contain("lineNumber");
        options.ResponseFormat.Should().BeNull("the shared options are also used for plain-text replies");
    }

    [Fact]
    public async Task ParsesResponse()
    {
        var agent = BuildAgent("""{"summary":"s","comments":[{"fileName":"a.py","lineNumber":2,"comment":"c","severity":30}]}""", new ChatOptions());

        var result = await agent.ReviewAsync("the code");

        result.Status.Should().Be(ReviewStatus.Success);
        result.LineComments.Should().ContainSingle(c => c.LineNumber == 2 && c.Severity == 30);
    }
}
