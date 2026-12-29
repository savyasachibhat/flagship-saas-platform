namespace SupportHub.Api.Domain.Entities.Billing;

/// <summary>
/// Stripe can send the same webhook event more than once (it retries if it doesn't get a fast
/// 200 OK). Every event id already handled is remembered so a repeat delivery is a safe no-op
/// instead of double-activating a subscription.
/// </summary>
public class ProcessedWebhookEvent
{
    public int Id { get; set; }
    public required string StripeEventId { get; set; }
    public required string EventType { get; set; }
    public DateTime ProcessedAtUtc { get; set; } = DateTime.UtcNow;
}
