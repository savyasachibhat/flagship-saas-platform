using SupportHub.Api.Models.Dtos;

namespace SupportHub.Api.Infrastructure.Caching;

/// <summary>
/// Caches the whole plan catalog as one entry - there's no plan-management endpoint in this API
/// (plans are seeded once at startup, see BillingSeeder), so this is the simplest possible
/// cache-aside case: effectively-static reference data with no invalidation story at all beyond
/// a TTL, included specifically to show that distinction against ITenantLookupCache (immutable
/// but keyed by the caller) and the deliberately-NOT-cached ticket search (genuinely volatile).
/// </summary>
public interface ISubscriptionPlanCatalogCache
{
    Task<IReadOnlyList<PlanResponse>?> GetAsync();
    Task SetAsync(IReadOnlyList<PlanResponse> plans, TimeSpan ttl);
}
