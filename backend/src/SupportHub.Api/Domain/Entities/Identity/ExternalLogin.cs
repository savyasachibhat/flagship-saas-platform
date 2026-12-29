using SupportHub.Api.Domain.ValueObjects;

namespace SupportHub.Api.Domain.Entities.Identity;

/// <summary>
/// One row per (external provider, external account) linked to a local User - the same local
/// account can have several of these. Provider is a plain string ("Google"/"GitHub"/"Oidc"),
/// not an enum, so adding a new provider is config + registration, never a migration.
/// </summary>
public class ExternalLogin
{
    public int Id { get; set; }
    public required string Provider { get; set; }

    /// <summary>The external provider's own stable user id (its `sub`/NameIdentifier claim) - never its email.</summary>
    public required string ProviderKey { get; set; }

    /// <summary>
    /// Denormalized from User.TenantId at link time - the unique index is (Provider,
    /// ProviderKey, TenantId), not just (Provider, ProviderKey), so the same external account
    /// (e.g. one Google user) can be linked to a different User per tenant it's invited into,
    /// rather than being globally claimed by whichever tenant links it first. Every lookup by
    /// (provider, providerKey) must also filter on the currently-resolving TenantId - otherwise
    /// it could return a different tenant's linked User.
    /// </summary>
    public TenantId TenantId { get; set; }

    public DateTime CreatedAtUtc { get; set; } = DateTime.UtcNow;

    public UserId UserId { get; set; }
    public User User { get; set; } = null!;
}
