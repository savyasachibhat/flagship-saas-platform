using SupportHub.Api.Domain.Abstractions;
using SupportHub.Api.Domain.ValueObjects;

namespace SupportHub.Api.Domain.Entities.Billing;

public enum TenantSubscriptionStatus
{
    Pending,
    Active,
    Failed,
    Cancelled,
}

/// <summary>
/// One row per plan-upgrade attempt for a tenant - tenant-scoped like every other tenant entity
/// (picks up the same generic query filter in SupportHubDbContext), replacing 08-payments-
/// webhooks' Order for this domain. A tenant's *current* plan is its most recent Active row;
/// upgrading again later creates a new row rather than mutating history, same reasoning as that
/// project's Order-per-purchase model.
/// </summary>
public class TenantSubscription : ITenantScoped
{
    public int Id { get; set; }
    public TenantId TenantId { get; set; }
    public int PlanId { get; set; }
    public required string PlanName { get; set; }
    public required string BillingEmail { get; set; }
    public TenantSubscriptionStatus Status { get; set; } = TenantSubscriptionStatus.Pending;
    public long AmountInPaise { get; set; }
    public string Currency { get; set; } = "inr";

    /// <summary>The Stripe Checkout Session tied to this attempt, once one has been created.</summary>
    public string? StripeCheckoutSessionId { get; set; }

    public DateTime CreatedAtUtc { get; set; } = DateTime.UtcNow;
    public DateTime? ActivatedAtUtc { get; set; }
}
