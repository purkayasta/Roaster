/// <summary>
/// Author: Pritom Purkayasta
//  Copyright (c) Pritom Purkayasta All rights reserved.
//  FREE TO USE TO CONNECT THE WORLD
/// </summary>
using FluentAssertions;
using MassTransit;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using Moq;
using Roaster.Consumer.Processors;
using Roaster.Consumer.Services;
using Roaster.Consumer.Tests.Helpers;
using Roaster.Contracts.Events;
using Roaster.Data.Context;
using Roaster.Data.Models;
using Roaster.Reviewer.Abstractions;
using Roaster.Reviewer.Models;
using Roaster.Reviewer.Options;

namespace Roaster.Consumer.Tests;

public sealed class ReviewProcessorTests : IDisposable
{
    private readonly RoasterDbContext _db;
    private readonly Mock<IPublishEndpoint> _publisher;
    private readonly Mock<IAiReviewService> _ai;
    private readonly CodeReviewService _service;
    private readonly ReviewProcessor _consumer;

    public ReviewProcessorTests()
    {
        var options = new DbContextOptionsBuilder<RoasterDbContext>()
            .UseSqlite("DataSource=:memory:")
            .Options;
        _db = new RoasterDbContext(options);
        _db.Database.OpenConnection(); // the in-memory database lives as long as the connection
        _db.Database.EnsureCreated();
        _publisher = new Mock<IPublishEndpoint>();
        _ai = new Mock<IAiReviewService>();

        var ollamaOpts = Options.Create(new OllamaOptions { Endpoint = "http://localhost:11434", ModelId = "test-model" });
        _service = new CodeReviewService(_db, _publisher.Object, _ai.Object, ollamaOpts,
            NullLogger<CodeReviewService>.Instance);
        _consumer = new ReviewProcessor(_service);
    }

    public void Dispose() => _db.Dispose();

    private async Task<Submission> SeedSubmission()
    {
        var session = new Session { Name = "test", CreatedAt = DateTime.UtcNow };
        _db.Sessions.Add(session);
        await _db.SaveChangesAsync();

        var sub = new Submission
        {
            SessionId = session.Id,
            Payloads  = [new Payload { FileName = "main.cs", Content = "var x = 1;", Language = "csharp" }],
            CreatedAt = DateTime.UtcNow,
            UpdatedAt = DateTime.UtcNow
        };
        _db.Submissions.Add(sub);
        await _db.SaveChangesAsync();
        return sub;
    }

    [Fact]
    public async Task SubmissionNotFound_ReturnsWithoutThrowing()
    {
        var ctx = FakeConsumeContext.For(new SubmissionCreatedEvent(999L, Guid.NewGuid(), DateTime.UtcNow));
        await _consumer.Consume(ctx); // should not throw
    }

    [Fact]
    public async Task HappyPath_StatusCyclesPendingToCompleted()
    {
        var sub = await SeedSubmission();
        _ai.Setup(a => a.ReviewCodeAsync(It.IsAny<IReadOnlyList<CodeFileInput>>(), It.IsAny<CancellationToken>()))
           .ReturnsAsync(new ReviewerResult(ReviewStatus.Success, []));

        var ctx = FakeConsumeContext.For(new SubmissionCreatedEvent(sub.Id, Guid.NewGuid(), DateTime.UtcNow));
        await _consumer.Consume(ctx);

        var updated = await _db.Submissions.FindAsync(sub.Id);
        updated!.Status.Should().Be(SubmissionStatus.Completed);
    }

    [Fact]
    public async Task HappyPath_ReviewAndMetricsSaved()
    {
        var sub = await SeedSubmission();
        _ai.Setup(a => a.ReviewCodeAsync(It.IsAny<IReadOnlyList<CodeFileInput>>(), It.IsAny<CancellationToken>()))
           .ReturnsAsync(new ReviewerResult(ReviewStatus.Success, [new AiLineComment(3, "use const", 10)]));

        var ctx = FakeConsumeContext.For(new SubmissionCreatedEvent(sub.Id, Guid.NewGuid(), DateTime.UtcNow));
        await _consumer.Consume(ctx);

        _db.Reviews.Should().HaveCount(1);
        _db.Reviews.First().Summary.Should().BeNull();
        _db.ReviewMetrics.Should().HaveCount(1);
        _db.ReviewMetrics.First().CommentCount.Should().Be(1);
    }

    [Fact]
    public async Task HappyPath_EventsWritten()
    {
        var sub = await SeedSubmission();
        _ai.Setup(a => a.ReviewCodeAsync(It.IsAny<IReadOnlyList<CodeFileInput>>(), It.IsAny<CancellationToken>()))
           .ReturnsAsync(new ReviewerResult(ReviewStatus.Success, []));

        var ctx = FakeConsumeContext.For(new SubmissionCreatedEvent(sub.Id, Guid.NewGuid(), DateTime.UtcNow));
        await _consumer.Consume(ctx);

        var events = _db.Events.Where(e => e.SubmissionId == sub.Id).ToList();
        events.Should().Contain(e => e.EventType == EventType.ProcessingStarted);
        events.Should().Contain(e => e.EventType == EventType.ReviewCompleted);
    }

    [Fact]
    public async Task HappyPath_OneAgentCompletedEventPerAgent()
    {
        var sub = await SeedSubmission();
        _ai.Setup(a => a.ReviewCodeAsync(It.IsAny<IReadOnlyList<CodeFileInput>>(), It.IsAny<CancellationToken>()))
           .ReturnsAsync(new ReviewerResult(ReviewStatus.Success, [])
           {
               AgentResults =
               [
                   new AgentReviewResult("Security", ReviewStatus.Success, "locked down", 0),
                   new AgentReviewResult("Bug", ReviewStatus.Success, "one bug", 1),
                   new AgentReviewResult("Syntax", ReviewStatus.Success, "messy", 2),
               ]
           });

        var ctx = FakeConsumeContext.For(new SubmissionCreatedEvent(sub.Id, Guid.NewGuid(), DateTime.UtcNow));
        await _consumer.Consume(ctx);

        _db.Events.Count(e => e.EventType == EventType.AgentCompleted).Should().Be(3);
    }

    [Fact]
    public async Task HappyPath_AgentCompletedEventCarriesSummaryInMetadata()
    {
        var sub = await SeedSubmission();
        _ai.Setup(a => a.ReviewCodeAsync(It.IsAny<IReadOnlyList<CodeFileInput>>(), It.IsAny<CancellationToken>()))
           .ReturnsAsync(new ReviewerResult(ReviewStatus.Success, [])
           {
               AgentResults = [new AgentReviewResult("Bug", ReviewStatus.Success, "found a real bug", 1)]
           });

        var ctx = FakeConsumeContext.For(new SubmissionCreatedEvent(sub.Id, Guid.NewGuid(), DateTime.UtcNow));
        await _consumer.Consume(ctx);

        var agentEvent = _db.Events.Single(e => e.EventType == EventType.AgentCompleted);
        agentEvent.Metadata.Should().Contain("found a real bug");
    }

    [Fact]
    public async Task HappyPath_ReviewCompletedEventPublished()
    {
        var sub = await SeedSubmission();
        _ai.Setup(a => a.ReviewCodeAsync(It.IsAny<IReadOnlyList<CodeFileInput>>(), It.IsAny<CancellationToken>()))
           .ReturnsAsync(new ReviewerResult(ReviewStatus.Success, []));

        var ctx = FakeConsumeContext.For(new SubmissionCreatedEvent(sub.Id, Guid.NewGuid(), DateTime.UtcNow));
        await _consumer.Consume(ctx);

        _publisher.Verify(p => p.Publish(It.IsAny<ReviewCompletedEvent>(), It.IsAny<CancellationToken>()), Times.Once);
    }

    [Fact]
    public async Task CompletedSubmission_DiscardedWithoutAiCallOrPublish()
    {
        var sub = await SeedSubmission();
        sub.Status = SubmissionStatus.Completed;
        await _db.SaveChangesAsync();

        await _consumer.Consume(FakeConsumeContext.For(new SubmissionCreatedEvent(sub.Id, Guid.NewGuid(), DateTime.UtcNow)));

        _ai.Verify(a => a.ReviewCodeAsync(It.IsAny<IReadOnlyList<CodeFileInput>>(), It.IsAny<CancellationToken>()), Times.Never);
        _publisher.Verify(p => p.Publish(It.IsAny<ReviewCompletedEvent>(), It.IsAny<CancellationToken>()), Times.Never);
    }

    // Processing = worker died mid-review and the message was redelivered; Failed = manual replay.
    [Theory]
    [InlineData(SubmissionStatus.Processing)]
    [InlineData(SubmissionStatus.Failed)]
    public async Task UnfinishedSubmission_IsReviewedAgain(SubmissionStatus status)
    {
        var sub = await SeedSubmission();
        sub.Status = status;
        await _db.SaveChangesAsync();
        _ai.Setup(a => a.ReviewCodeAsync(It.IsAny<IReadOnlyList<CodeFileInput>>(), It.IsAny<CancellationToken>()))
           .ReturnsAsync(new ReviewerResult(ReviewStatus.Success, []));

        await _consumer.Consume(FakeConsumeContext.For(new SubmissionCreatedEvent(sub.Id, Guid.NewGuid(), DateTime.UtcNow)));

        (await _db.Submissions.FindAsync(sub.Id))!.Status.Should().Be(SubmissionStatus.Completed);
    }

    [Fact]
    public async Task AiThrowsThenSucceeds_RetryCompletesTheReview()
    {
        var sub = await SeedSubmission();
        _ai.SetupSequence(a => a.ReviewCodeAsync(It.IsAny<IReadOnlyList<CodeFileInput>>(), It.IsAny<CancellationToken>()))
           .ThrowsAsync(new InvalidOperationException("ollama down"))
           .ReturnsAsync(new ReviewerResult(ReviewStatus.Success, []));
        var ctx = FakeConsumeContext.For(new SubmissionCreatedEvent(sub.Id, Guid.NewGuid(), DateTime.UtcNow));

        await Assert.ThrowsAsync<InvalidOperationException>(() => _consumer.Consume(ctx));
        (await _db.Submissions.FindAsync(sub.Id))!.Status.Should().Be(SubmissionStatus.Processing);

        await _consumer.Consume(ctx);
        (await _db.Submissions.FindAsync(sub.Id))!.Status.Should().Be(SubmissionStatus.Completed);
        _db.Reviews.Should().HaveCount(1);
    }

    [Fact]
    public async Task AiThrowsOnLastAttempt_StatusSetToFailed_ExceptionRethrown()
    {
        var sub = await SeedSubmission();
        _ai.Setup(a => a.ReviewCodeAsync(It.IsAny<IReadOnlyList<CodeFileInput>>(), It.IsAny<CancellationToken>()))
           .ThrowsAsync(new InvalidOperationException("ollama down"));
        var msg = new SubmissionCreatedEvent(sub.Id, Guid.NewGuid(), DateTime.UtcNow);

        await Assert.ThrowsAsync<InvalidOperationException>(() => _service.ProcessAsync(msg, isLastAttempt: true, CancellationToken.None));

        (await _db.Submissions.FindAsync(sub.Id))!.Status.Should().Be(SubmissionStatus.Failed);
        _db.Events.Should().Contain(e => e.EventType == EventType.Failed);
    }

    [Fact]
    public async Task SomeAgentsFailed_SummaryNamesThem()
    {
        var sub = await SeedSubmission();
        _ai.Setup(a => a.ReviewCodeAsync(It.IsAny<IReadOnlyList<CodeFileInput>>(), It.IsAny<CancellationToken>()))
           .ReturnsAsync(new ReviewerResult(ReviewStatus.Success, [], "fine")
           {
               AgentResults =
               [
                   new AgentReviewResult("Bug", ReviewStatus.Success, "fine", 0),
                   new AgentReviewResult("Security", ReviewStatus.Failed, null, 0),
               ]
           });

        await _consumer.Consume(FakeConsumeContext.For(new SubmissionCreatedEvent(sub.Id, Guid.NewGuid(), DateTime.UtcNow)));

        _db.Reviews.Single().Summary.Should().Be("fine\n\nThese reviewers failed, so their checks are missing: Security");
    }

    [Fact]
    public async Task PermanentAiError_FailsAtOnce_WithDetailsInTheEvent()
    {
        var sub = await SeedSubmission();
        _ai.Setup(a => a.ReviewCodeAsync(It.IsAny<IReadOnlyList<CodeFileInput>>(), It.IsAny<CancellationToken>()))
           .ThrowsAsync(new AiServiceException("Security failed: model not found", "Security", "m:1b",
               "http://ollama:11434", 404, isTransient: false, new HttpRequestException("404")));
        var msg = new SubmissionCreatedEvent(sub.Id, Guid.NewGuid(), DateTime.UtcNow);

        await Assert.ThrowsAsync<AiServiceException>(() => _service.ProcessAsync(msg, isLastAttempt: false, CancellationToken.None));

        (await _db.Submissions.FindAsync(sub.Id))!.Status.Should().Be(SubmissionStatus.Failed);
        var metadata = _db.Events.Single(e => e.EventType == EventType.Failed).Metadata;
        metadata.Should().Contain("\"error\":\"Security failed: model not found\"")
            .And.Contain("\"caller\":\"Security\"")
            .And.Contain("\"model\":\"m:1b\"")
            .And.Contain("\"statusCode\":404")
            .And.Contain("\"willRetry\":false");
    }

    [Fact]
    public async Task TransientAiError_BeforeLastAttempt_StaysProcessing_AndSaysItWillRetry()
    {
        var sub = await SeedSubmission();
        _ai.Setup(a => a.ReviewCodeAsync(It.IsAny<IReadOnlyList<CodeFileInput>>(), It.IsAny<CancellationToken>()))
           .ThrowsAsync(new InvalidOperationException("ollama down"));
        var msg = new SubmissionCreatedEvent(sub.Id, Guid.NewGuid(), DateTime.UtcNow);

        await Assert.ThrowsAsync<InvalidOperationException>(() => _service.ProcessAsync(msg, isLastAttempt: false, CancellationToken.None));

        (await _db.Submissions.FindAsync(sub.Id))!.Status.Should().Be(SubmissionStatus.Processing);
        _db.Events.Single(e => e.EventType == EventType.Failed).Metadata.Should()
            .Contain("\"type\":\"InvalidOperationException\"").And.Contain("\"willRetry\":true");
    }
}
