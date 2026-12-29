using SupportHub.Api.Application.Abstractions;
using SupportHub.Api.Domain.ValueObjects;

namespace SupportHub.Api.Infrastructure.Tenancy;

/// <summary>
/// Registered Scoped (see Program.cs) - one instance per HTTP request (or per background-job
/// iteration), set exactly once by TenantResolutionMiddleware near the start of the pipeline,
/// then read by SupportHubDbContext's query filters for the rest of that same request.
/// </summary>
public sealed class CurrentTenantService : ICurrentTenantService
{
    public TenantId? TenantId { get; private set; }

    public void Set(TenantId tenantId) => TenantId = tenantId;
}
