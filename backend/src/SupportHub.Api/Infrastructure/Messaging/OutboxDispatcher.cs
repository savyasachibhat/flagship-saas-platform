using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using SupportHub.Api.Application.Abstractions;
using SupportHub.Api.Application.Billing.Events;
using SupportHub.Api.Infrastructure.Observability;
using SupportHub.Api.Infrastructure.Persistence;

namespace SupportHub.Api.Infrastructure.Messaging;

/// <summary>
/// Polls OutboxMessages for rows nobody has published yet and publishes them - the other half of
/// the outbox pattern (see OutboxMessage's own doc comment for the dual-write problem this
/// solves). Retries indefinitely on failure rather than giving up after N attempts - there's no
/// "poison payload" failure mode on the producer side, only "the broker isn't reachable yet."
/// </summary>
public sealed class OutboxDispatcher(IServiceScopeFactory scopeFactory, SupportHubMetrics metrics, ILogger<OutboxDispatcher> logger) : BackgroundService
{
    // Overridable so tests don't need to wait multiple real seconds for the outbox to drain.
    public static TimeSpan PollInterval { get; set; } = TimeSpan.FromSeconds(2);
    private const int BatchSize = 20;
    private const int AttemptsBeforeLoudLogging = 5;

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        using var timer = new PeriodicTimer(PollInterval);

        while (await timer.WaitForNextTickAsync(stoppingToken))
        {
            await DispatchPendingAsync(stoppingToken);
        }
    }

    private async Task DispatchPendingAsync(CancellationToken cancellationToken)
    {
        using var scope = scopeFactory.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<SupportHubDbContext>();
        var publisher = scope.ServiceProvider.GetRequiredService<ISubscriptionEventPublisher>();

        var pending = await db.OutboxMessages
            .Where(m => m.PublishedAtUtc == null)
            .OrderBy(m => m.CreatedAtUtc)
            .Take(BatchSize)
            .ToListAsync(cancellationToken);

        foreach (var message in pending)
        {
            try
            {
                switch (message.EventType)
                {
                    case nameof(SubscriptionActivatedMessage):
                        var evt = JsonSerializer.Deserialize<SubscriptionActivatedMessage>(message.Payload)
                            ?? throw new InvalidOperationException("Outbox payload deserialized to null.");
                        await publisher.PublishAsync(evt, cancellationToken);
                        break;
                    default:
                        logger.LogError("Unknown outbox event type {EventType} for message {MessageId} - cannot dispatch", message.EventType, message.Id);
                        continue;
                }

                message.PublishedAtUtc = DateTime.UtcNow;
                metrics.RecordOutboxPublished();
                logger.LogInformation("Outbox message {MessageId} ({EventType}) published after {Attempts} attempt(s)", message.Id, message.EventType, message.Attempts + 1);
            }
            catch (Exception ex)
            {
                message.Attempts++;
                message.LastError = ex.Message;
                metrics.RecordOutboxPublishFailure();

                if (message.Attempts >= AttemptsBeforeLoudLogging)
                {
                    logger.LogError(ex, "Outbox message {MessageId} ({EventType}) has failed {Attempts} times - still retrying, but this needs attention", message.Id, message.EventType, message.Attempts);
                }
                else
                {
                    logger.LogWarning(ex, "Outbox message {MessageId} ({EventType}) failed to publish (attempt {Attempts}) - will retry", message.Id, message.EventType, message.Attempts);
                }
            }
        }

        if (pending.Count > 0)
        {
            await db.SaveChangesAsync(cancellationToken);
        }
    }
}
