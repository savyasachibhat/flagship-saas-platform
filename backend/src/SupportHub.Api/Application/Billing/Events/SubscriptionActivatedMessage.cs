namespace SupportHub.Api.Application.Billing.Events;

/// <summary>The payload carried through the outbox + message bus - crosses a real broker as JSON, so it's a plain serializable record, not a domain entity.</summary>
public record SubscriptionActivatedMessage(int TenantSubscriptionId, Guid TenantId, string PlanName, string BillingEmail, string CorrelationId);
