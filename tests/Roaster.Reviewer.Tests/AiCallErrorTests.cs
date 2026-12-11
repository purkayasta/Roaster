/// <summary>
/// Author: Pritom Purkayasta
//  Copyright (c) Pritom Purkayasta All rights reserved.
//  FREE TO USE TO CONNECT THE WORLD
/// </summary>
using System.Net;
using FluentAssertions;
using Microsoft.Extensions.AI;
using Microsoft.Extensions.Logging.Abstractions;
using Moq;
using Roaster.Reviewer.Abstractions;
using Roaster.Reviewer.Models;
using Roaster.Reviewer.Services;

namespace Roaster.Reviewer.Tests;

public sealed class AiCallErrorTests
{
    private static readonly IReadOnlyList<CodeFileInput> Files = [new("main.cs", "class A { }", "csharp")];

    private static readonly HttpRequestException ModelMissing =
        new("Ollama returned 404 Not Found: model 'test-model:1b' not found", null, HttpStatusCode.NotFound);

    private static readonly HttpRequestException OllamaDown = new("Connection refused");

    private static AiReviewService Service(IChatClient? chat = null, params IReviewAgent[] agents) =>
        new(agents, chat ?? Mock.Of<IChatClient>(), new ChatOptions(), TestOllama.Options, NullLogger<AiReviewService>.Instance);

    private static Mock<IReviewAgent> Agent(string name)
    {
        var mock = new Mock<IReviewAgent>();
        mock.SetupGet(a => a.Name).Returns(name);
        return mock;
    }

    [Fact]
    public async Task MissingModel_StopsAtOnce_WithModelEndpointAndPullHint()
    {
        var security = Agent("Security");
        security.Setup(a => a.ReviewAsync(It.IsAny<string>(), It.IsAny<CancellationToken>())).ThrowsAsync(ModelMissing);
        var bug = Agent("Bug");

        var ex = await Assert.ThrowsAsync<AiServiceException>(() => Service(null, security.Object, bug.Object).ReviewCodeAsync(Files));

        ex.IsTransient.Should().BeFalse();
        ex.StatusCode.Should().Be(404);
        ex.Caller.Should().Be("Security");
        ex.Message.Should().Contain("http://ollama:11434")
            .And.Contain("model 'test-model:1b' not found")
            .And.Contain("ollama pull test-model:1b");
        bug.Verify(a => a.ReviewAsync(It.IsAny<string>(), It.IsAny<CancellationToken>()), Times.Never);
    }

    [Fact]
    public async Task OneAgentCannotReachOllama_OthersStillRun()
    {
        var security = Agent("Security");
        security.Setup(a => a.ReviewAsync(It.IsAny<string>(), It.IsAny<CancellationToken>())).ThrowsAsync(OllamaDown);
        var bug = Agent("Bug");
        bug.Setup(a => a.ReviewAsync(It.IsAny<string>(), It.IsAny<CancellationToken>()))
           .ReturnsAsync(new ReviewerResult(ReviewStatus.Success, [], "ok"));

        var result = await Service(null, security.Object, bug.Object).ReviewCodeAsync(Files);

        result.Status.Should().Be(ReviewStatus.Success);
        var failed = result.AgentResults.Single(a => a.AgentName == "Security");
        failed.Status.Should().Be(ReviewStatus.Failed);
        failed.Summary.Should().Contain("Cannot reach Ollama");
    }

    [Fact]
    public async Task AllAgentsCannotReachOllama_ThrowsTransientSoTheReviewIsRetried()
    {
        var security = Agent("Security");
        security.Setup(a => a.ReviewAsync(It.IsAny<string>(), It.IsAny<CancellationToken>())).ThrowsAsync(OllamaDown);

        var ex = await Assert.ThrowsAsync<AiServiceException>(() => Service(null, security.Object).ReviewCodeAsync(Files));

        ex.IsTransient.Should().BeTrue();
        ex.StatusCode.Should().BeNull();
    }

    [Fact]
    public async Task ReplyFails_WrapsWithReplyCaller()
    {
        var chat = new Mock<IChatClient>();
        chat.Setup(c => c.GetResponseAsync(
                It.IsAny<IEnumerable<ChatMessage>>(), It.IsAny<ChatOptions?>(), It.IsAny<CancellationToken>()))
            .ThrowsAsync(ModelMissing);

        var ex = await Assert.ThrowsAsync<AiServiceException>(() =>
            Service(chat.Object).ReplyToThreadAsync("code", "comment", [], "why?"));

        ex.Caller.Should().Be("Reply");
        ex.IsTransient.Should().BeFalse();
    }
}
