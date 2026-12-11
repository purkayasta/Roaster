/// <summary>
/// Author: Pritom Purkayasta
//  Copyright (c) Pritom Purkayasta All rights reserved.
//  FREE TO USE TO CONNECT THE WORLD
/// </summary>
using MassTransit;
using Roaster.Consumer.Services;
using Roaster.Contracts.Events;
using SerilogContext = Serilog.Context.LogContext;

namespace Roaster.Consumer.Processors;

public sealed class ReplyProcessor(ThreadReplyService service) : IConsumer<ReplyEvent>
{
    public static readonly TimeSpan[] RetryIntervals =
        [TimeSpan.FromSeconds(3), TimeSpan.FromSeconds(10), TimeSpan.FromSeconds(30)];

    public async Task Consume(ConsumeContext<ReplyEvent> context)
    {
        var msg = context.Message;

        using (SerilogContext.PushProperty("CorrelationId", msg.CorrelationId))
        using (SerilogContext.PushProperty("SubmissionId", msg.SubmissionId))
        {
            await service.ProcessAsync(msg, context.GetRetryAttempt() >= RetryIntervals.Length, context.CancellationToken);
        }
    }
}
