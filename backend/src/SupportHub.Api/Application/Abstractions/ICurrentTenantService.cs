using SupportHub.Api.Domain.ValueObjects;

namespace SupportHub.Api.Application.Abstractions;

/// <summary>
/// The one thing SupportHubDbContext's global query filters actually read from. Deliberately an
/// abstraction the DbContext depends on, rather than the DbContext reading IHttpContextAccessor
/// directly - a background job (see the escalation sweep) that processes every tenant in turn
/// has no HTTP request to read a tenant from at all, and needs to set this per-tenant-iteration
/// instead; TenantResolutionMiddleware is only one of (potentially) several ways this gets set,
/// not baked into the DbContext's own assumptions about where "current tenant" comes from.
/// </summary>
public interface ICurrentTenantService
{
    TenantId? TenantId { get; }

    void Set(TenantId tenantId);
}
