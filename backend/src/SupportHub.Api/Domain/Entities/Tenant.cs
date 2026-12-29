using SupportHub.Api.Domain.Abstractions;
using SupportHub.Api.Domain.ValueObjects;

namespace SupportHub.Api.Domain.Entities;

/// <summary>
/// Deliberately not tenant-scoped itself (it has no TenantId column pointing at itself) - this
/// is the one table every tenant's data ultimately hangs off of, so it's the one entity the
/// global query filter (see Infrastructure/Persistence/SupportHubDbContext) does NOT apply to.
/// </summary>
public sealed class Tenant : Entity<TenantId>
{
    public string Name { get; private set; } = null!;
    public string Slug { get; private set; } = null!;
    public DateTime CreatedAtUtc { get; private set; }

    private Tenant() { } // EF Core

    public static Tenant Create(string name, string slug)
    {
        if (string.IsNullOrWhiteSpace(slug))
        {
            throw new ArgumentException("A tenant needs a URL-safe slug (used for subdomain-based resolution).", nameof(slug));
        }

        return new Tenant
        {
            Id = TenantId.New(),
            Name = name,
            Slug = slug.ToLowerInvariant(),
            CreatedAtUtc = DateTime.UtcNow,
        };
    }
}
