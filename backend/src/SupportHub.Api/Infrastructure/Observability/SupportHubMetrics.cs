using System.Diagnostics.Metrics;

namespace SupportHub.Api.Infrastructure.Observability;

/// <summary>
/// Custom business metrics, on top of the auto-instrumented ASP.NET Core/HttpClient/runtime
/// metrics - "how many requests per second" doesn't tell you "are tenants actually using the
/// product, and is billing actually converting." Registered as a singleton so the same
/// Meter/counters are reused across requests - matches 10-microservices' OrderMetrics pattern.
/// </summary>
public sealed class SupportHubMetrics
{
    public const string MeterName = "SupportHub.Business";

    private readonly Counter<long> _ticketsCreated;
    private readonly Counter<long> _ticketsClosed;
    private readonly Counter<long> _ticketsEscalated;
    private readonly Counter<long> _checkoutsCreated;
    private readonly Counter<long> _subscriptionsActivated;
    private readonly Counter<long> _outboxPublished;
    private readonly Counter<long> _outboxPublishFailures;

    public SupportHubMetrics(IMeterFactory meterFactory)
    {
        var meter = meterFactory.Create(MeterName);
        _ticketsCreated = meter.CreateCounter<long>("tickets.created", description: "Number of tickets created.");
        _ticketsClosed = meter.CreateCounter<long>("tickets.closed", description: "Number of tickets closed.");
        _ticketsEscalated = meter.CreateCounter<long>("tickets.escalated", description: "Number of tickets auto-escalated for being overdue.");
        _checkoutsCreated = meter.CreateCounter<long>("billing.checkouts_created", description: "Number of Stripe Checkout Sessions created.");
        _subscriptionsActivated = meter.CreateCounter<long>("billing.subscriptions_activated", description: "Number of subscriptions activated via a Stripe webhook.");
        _outboxPublished = meter.CreateCounter<long>("outbox.published", description: "Number of outbox messages successfully published.");
        _outboxPublishFailures = meter.CreateCounter<long>("outbox.publish_failures", description: "Number of outbox publish attempts that failed and will be retried.");
    }

    public void RecordTicketCreated() => _ticketsCreated.Add(1);
    public void RecordTicketClosed() => _ticketsClosed.Add(1);
    public void RecordTicketEscalated() => _ticketsEscalated.Add(1);
    public void RecordCheckoutCreated(string planName) => _checkoutsCreated.Add(1, new KeyValuePair<string, object?>("plan", planName));
    public void RecordSubscriptionActivated(string planName) => _subscriptionsActivated.Add(1, new KeyValuePair<string, object?>("plan", planName));
    public void RecordOutboxPublished() => _outboxPublished.Add(1);
    public void RecordOutboxPublishFailure() => _outboxPublishFailures.Add(1);
}
