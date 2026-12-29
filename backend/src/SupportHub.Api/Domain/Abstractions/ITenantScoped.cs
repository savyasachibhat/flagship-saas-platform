using SupportHub.Api.Domain.ValueObjects;

namespace SupportHub.Api.Domain.Abstractions;

/// <summary>
/// Implemented by every entity that belongs to exactly one tenant - SupportHubDbContext applies
/// a global query filter to every type implementing this interface via reflection in
/// OnModelCreating, rather than one hand-written HasQueryFilter call per entity. New tenant-
/// scoped entities get the isolation guarantee automatically just by implementing this, instead
/// of someone having to remember to also go add a filter for it.
/// </summary>
public interface ITenantScoped
{
    TenantId TenantId { get; }
}
