namespace SupportHub.Api.Infrastructure.Caching;

public record CachedTenant(Guid Id, string Slug);

/// <summary>
/// Caches tenant-by-slug lookups - the one query TenantResolutionMiddleware runs on every
/// single pre-authentication request (register/login/refresh/revoke/external-login all resolve
/// tenant from the header), making it the hottest read path in the whole API. Tenants are
/// effectively immutable once created (no update/rename endpoint exists), so there's no
/// invalidation story needed beyond a TTL - unlike ticket search, which is deliberately NOT
/// cached for exactly the opposite reason (see this project's README "Caching" section).
/// </summary>
public interface ITenantLookupCache
{
    Task<CachedTenant?> GetAsync(string slug);
    Task SetAsync(string slug, CachedTenant tenant, TimeSpan ttl);
}
