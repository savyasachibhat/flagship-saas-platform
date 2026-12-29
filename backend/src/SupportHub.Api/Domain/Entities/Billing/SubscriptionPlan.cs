namespace SupportHub.Api.Domain.Entities.Billing;

/// <summary>
/// A shared, platform-wide catalog (not tenant-scoped) - every tenant picks from the same three
/// plans. Seeded once at startup (see BillingSeeder), not created through the API - a real
/// product would manage this from an internal admin tool, not expose plan CRUD to tenants.
/// </summary>
public class SubscriptionPlan
{
    public int Id { get; set; }
    public required string Name { get; set; }
    public required string Description { get; set; }
    public long PriceInPaise { get; set; }
    public string Currency { get; set; } = "inr";
    public string BillingPeriodLabel { get; set; } = "per month";
}
