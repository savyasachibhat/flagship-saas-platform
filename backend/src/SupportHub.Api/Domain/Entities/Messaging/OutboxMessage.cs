namespace SupportHub.Api.Domain.Entities.Messaging;

/// <summary>
/// The outbox pattern: instead of (1) saving a state change, then (2) separately publishing a
/// message to the broker - two independent operations where step 2 can fail after step 1 already
/// committed (a dual-write problem - a broker outage at the exact moment of publish would mean
/// the subscription is Active but nobody ever gets notified) - this row is inserted in the
/// *same* SaveChangesAsync call, same transaction, as the state change itself (see
/// BillingWebhookService). OutboxDispatcher then publishes it, retrying indefinitely until it
/// succeeds - there's no "poison payload" failure mode here, only "the broker isn't reachable
/// yet," so unlike a consumer-side retry limit, a producer-side outage is always eventually
/// recoverable once the broker comes back.
///
/// Not tenant-scoped - this table is platform-internal plumbing a tenant's own user never
/// queries through the API, same category as ProcessedWebhookEvent/IdempotentRequest.
/// </summary>
public class OutboxMessage
{
    public int Id { get; set; }
    public required string EventType { get; set; }
    public required string Payload { get; set; }
    public required string CorrelationId { get; set; }
    public DateTime CreatedAtUtc { get; set; } = DateTime.UtcNow;
    public DateTime? PublishedAtUtc { get; set; }
    public int Attempts { get; set; }
    public string? LastError { get; set; }
}
