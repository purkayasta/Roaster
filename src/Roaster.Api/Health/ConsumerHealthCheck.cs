/// <summary>
/// Author: Pritom Purkayasta
//  Copyright (c) Pritom Purkayasta All rights reserved.
//  FREE TO USE TO CONNECT THE WORLD
/// </summary>
using Microsoft.Extensions.Diagnostics.HealthChecks;
using RabbitMQ.Client;
using RabbitMQ.Client.Exceptions;

namespace Roaster.Api.Health;

/// <summary>Checks that Roaster.Consumer is listening on its queues, using the queue's consumer count.</summary>
public sealed class ConsumerHealthCheck(ConnectionFactory factory) : IHealthCheck
{
    private static readonly string[] Queues = ["code-submitted", "user-thread-reply"];

    public async Task<HealthCheckResult> CheckHealthAsync(HealthCheckContext context, CancellationToken ct = default)
    {
        IConnection connection;
        try
        {
            connection = await factory.CreateConnectionAsync(ct);
        }
        catch (Exception ex)
        {
            return HealthCheckResult.Unhealthy("Cannot reach RabbitMQ, so the consumer cannot be checked.", ex);
        }

        await using (connection)
        {
            var idle = new List<string>(Queues.Length);
            foreach (var queue in Queues)
            {
                // A passive declare fails on a missing queue and closes the channel, so use one channel per queue.
                await using var channel = await connection.CreateChannelAsync(cancellationToken: ct);
                try
                {
                    var ok = await channel.QueueDeclarePassiveAsync(queue, ct);
                    if (ok.ConsumerCount == 0) idle.Add(queue);
                }
                catch (OperationInterruptedException)
                {
                    idle.Add(queue);
                }
            }

            return idle.Count == 0
                ? HealthCheckResult.Healthy($"Listening on {string.Join(", ", Queues)}.")
                : HealthCheckResult.Unhealthy($"No consumer on {string.Join(", ", idle)}. Is Roaster.Consumer running?");
        }
    }
}
