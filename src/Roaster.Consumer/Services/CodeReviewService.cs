/// <summary>
/// Author: Pritom Purkayasta
//  Copyright (c) Pritom Purkayasta All rights reserved.
//  FREE TO USE TO CONNECT THE WORLD
/// </summary>
using System.Diagnostics;
using System.Text.Json;
using MassTransit;
using Microsoft.Extensions.Options;
using Roaster.Contracts.Events;
using Roaster.Data.Context;
using Roaster.Data.Models;
using Roaster.Reviewer.Abstractions;
using Roaster.Reviewer.Models;
using Roaster.Reviewer.Options;
using Event = Roaster.Data.Models.Event;

namespace Roaster.Consumer.Services;

public sealed class CodeReviewService(
    RoasterDbContext db,
    IPublishEndpoint publisher,
    IAiReviewService ai,
    IOptions<OllamaOptions> ollamaOptions,
    ILogger<CodeReviewService> logger)
{
    public async Task ProcessAsync(SubmissionCreatedEvent msg, bool isLastAttempt, CancellationToken ct)
    {
        logger.LogInformation("Processing SubmissionCreatedEvent for submission {Id}", msg.SubmissionId);

        var submission = await db.Submissions.FindAsync([msg.SubmissionId], ct);
        if (submission is null)
        {
            logger.LogWarning("Submission {Id} not found — discarding", msg.SubmissionId);
            return;
        }

        // Anything unfinished gets reviewed: retries and redeliveries arrive as Processing or Failed.
        if (submission.Status is SubmissionStatus.Completed)
        {
            logger.LogWarning("Submission {Id} already completed — discarding. CorrelationId={CorrelationId}",
                msg.SubmissionId, msg.CorrelationId);
            return;
        }

        var processingStartedAt = DateTime.UtcNow;

        db.Events.Add(new Event
        {
            SubmissionId = submission.Id,
            SessionId = submission.SessionId,
            EventType = EventType.ProcessingStarted,
            CorrelationId = msg.CorrelationId,
            OccurredAt = processingStartedAt
        });
        submission.Status = SubmissionStatus.Processing;
        await db.SaveChangesAsync(ct);
        logger.LogInformation("Submission {Id} status → Processing", msg.SubmissionId);

        var stopwatch = Stopwatch.StartNew();
        Review review;

        try
        {
            var files = submission.Payloads
                .Select(f => new CodeFileInput(f.FileName, f.Content, f.Language))
                .ToList();

            if (files.Count == 0)
            {
                var noFilesMsg = $"No files to review for submission {msg.SubmissionId}";
                logger.LogWarning(noFilesMsg);
                submission.Status = SubmissionStatus.Failed;
                db.Events.Add(new Event
                {
                    SubmissionId = submission.Id,
                    SessionId = submission.SessionId,
                    EventType = EventType.Failed,
                    CorrelationId = msg.CorrelationId,
                    Metadata = JsonSerializer.Serialize(new { message = noFilesMsg }),
                    OccurredAt = DateTime.UtcNow
                });
                await db.SaveChangesAsync(ct);
                return;
            }

            var totalChars = files.Sum(f => f.Content.Length);
            logger.LogInformation("Calling AI review for submission {Id}, {FileCount} file(s), {TotalChars} total chars",
                msg.SubmissionId, files.Count, totalChars);

            var aiResult = await ai.ReviewCodeAsync(files, ct);

            logger.LogInformation("AI review completed for submission {Id} in {ElapsedMs}ms, status {Status}, {CommentCount} comments",
                msg.SubmissionId, stopwatch.ElapsedMilliseconds, aiResult.Status, aiResult.LineComments.Count);

            if (aiResult.Status is ReviewStatus.Failed)
            {
                var message = $"AI returned unparseable response for submission {msg.SubmissionId}";
                logger.LogWarning(message);
                submission.Status = SubmissionStatus.Failed;
                db.Events.Add(new Event
                {
                    SubmissionId = submission.Id,
                    SessionId = submission.SessionId,
                    EventType = EventType.Failed,
                    CorrelationId = msg.CorrelationId,
                    Metadata = JsonSerializer.Serialize(new { message }),
                    OccurredAt = DateTime.UtcNow
                });
                await db.SaveChangesAsync(ct);
                return;
            }

            var comments = aiResult.LineComments
                .GroupBy(c => (FileName: ResolveFileName(c.FileName, files), c.LineNumber))
                .Select(g => new ReviewLineComment
                {
                    FileName   = g.Key.FileName,
                    LineNumber = g.Key.LineNumber,
                    Comment    = string.Join("\n\n", g.Select(x => x.Comment).Where(s => !string.IsNullOrWhiteSpace(s))),
                    Severity   = (ReviewSeverity)g.Max(x => x.Severity)
                })
                .ToList();
            // 10: a failed agent must not look like it found nothing.
            var failedAgents = string.Join(", ", aiResult.AgentResults
                .Where(a => a.Status is not ReviewStatus.Success)
                .Select(a => a.AgentName));

            stopwatch.Stop();

            // Review, metrics, events and status are saved together so a retry never finds half a review.
            review = new Review
            {
                SubmissionId = submission.Id,
                Summary = failedAgents.Length == 0
                    ? aiResult.Summary
                    : $"{aiResult.Summary}\n\nThese reviewers failed, so their checks are missing: {failedAgents}".Trim(),
                Comments = comments,
                CreatedAt = DateTime.UtcNow
            };
            review.Metrics = new ReviewMetrics
            {
                ModelId = ollamaOptions.Value.ModelId,
                QueueWaitMs = (int)(processingStartedAt - msg.SubmittedAt).TotalMilliseconds,
                ReviewDurationMs = (int)stopwatch.Elapsed.TotalMilliseconds,
                TotalDurationMs = (int)(DateTime.UtcNow - msg.SubmittedAt).TotalMilliseconds,
                CommentCount = review.Comments.Count,
                CodeLengthChars = totalChars,
                CreatedAt = DateTime.UtcNow
            };
            db.Reviews.Add(review);
            submission.Status = SubmissionStatus.Completed;

            // One event per agent, carrying that agent's own summary in the metadata.
            foreach (var agentResult in aiResult.AgentResults)
            {
                db.Events.Add(new Event
                {
                    SubmissionId = submission.Id,
                    SessionId = submission.SessionId,
                    EventType = EventType.AgentCompleted,
                    CorrelationId = msg.CorrelationId,
                    Metadata = JsonSerializer.Serialize(new
                    {
                        agent = agentResult.AgentName,
                        status = agentResult.Status.ToString(),
                        summary = agentResult.Summary,
                        commentCount = agentResult.CommentCount
                    }),
                    OccurredAt = DateTime.UtcNow
                });
            }

            db.Events.Add(new Event
            {
                SubmissionId = submission.Id,
                SessionId = submission.SessionId,
                EventType = EventType.ReviewCompleted,
                CorrelationId = msg.CorrelationId,
                OccurredAt = DateTime.UtcNow
            });

            await db.SaveChangesAsync(ct);
            logger.LogInformation("Review {ReviewId} saved for submission {Id}, status → Completed, total {TotalMs}ms",
                review.Id, msg.SubmissionId, (int)(DateTime.UtcNow - msg.SubmittedAt).TotalMilliseconds);

        }
        catch (Exception ex)
        {
            // A retry cannot fix some errors, like a missing model, so the review fails now.
            var giveUp = isLastAttempt || ex is AiServiceException { IsTransient: false };

            // The stack trace is logged once, when we give up. Retries log one line.
            if (giveUp)
                logger.LogError(ex, "Review failed for submission {Id}, giving up: {Error}", msg.SubmissionId, ex.Message);
            else
                logger.LogWarning("Review attempt failed for submission {Id}, will retry: {Error}", msg.SubmissionId, ex.Message);

            // Drop the unsaved changes that may have caused the failure.
            db.ChangeTracker.Clear();
            if (giveUp && await db.Submissions.FindAsync([msg.SubmissionId], ct) is { } failed)
                failed.Status = SubmissionStatus.Failed;

            db.Events.Add(new Event
            {
                SubmissionId = submission.Id,
                SessionId = submission.SessionId,
                EventType = EventType.Failed,
                CorrelationId = msg.CorrelationId,
                Metadata = FailureMetadata.From(ex, willRetry: !giveUp),
                OccurredAt = DateTime.UtcNow
            });
            await db.SaveChangesAsync(ct);
            throw;
        }

        await publisher.Publish(new ReviewCompletedEvent(
            submission.Id, review.Id, msg.CorrelationId, DateTime.UtcNow), ct);

        logger.LogInformation("ReviewCompletedEvent published for submission {Id}", msg.SubmissionId);
    }

    // Resolve the AI-reported file name to one of the submitted files so every
    // comment maps to a real tab. Falls back to the first file when nothing matches.
    private string ResolveFileName(string? aiName, List<CodeFileInput> files)
    {
        if (!string.IsNullOrWhiteSpace(aiName))
        {
            var match = files.FirstOrDefault(f => string.Equals(f.FileName, aiName, StringComparison.OrdinalIgnoreCase))
                     ?? files.FirstOrDefault(f => string.Equals(Path.GetFileName(f.FileName), Path.GetFileName(aiName), StringComparison.OrdinalIgnoreCase));
            if (match is not null) return match.FileName ?? aiName;
            logger.LogWarning("AI comment references unknown file {File}; defaulting to {Default}", aiName, files[0].FileName);
        }
        return files[0].FileName ?? string.Empty;
    }
}
