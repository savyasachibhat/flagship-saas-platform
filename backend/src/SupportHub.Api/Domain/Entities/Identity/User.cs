using SupportHub.Api.Domain.Abstractions;
using SupportHub.Api.Domain.ValueObjects;

namespace SupportHub.Api.Domain.Entities.Identity;

/// <summary>
/// A tenant's own staff account (a support agent or admin), not a Customer (who submits
/// tickets but never logs into the dashboard). Tenant-scoped like every other tenant entity -
/// the same generic query filter in SupportHubDbContext applies here automatically.
/// </summary>
public sealed class User : Entity<UserId>, ITenantScoped, ISoftDeletable
{
    public TenantId TenantId { get; private set; }
    public EmailAddress Email { get; private set; } = null!;

    /// <summary>
    /// Null for a user who has only ever signed in via an external provider - they genuinely
    /// have no password to verify against. AuthController.Login checks for null explicitly
    /// before ever calling IPasswordHasher.Verify.
    /// </summary>
    public string? PasswordHash { get; private set; }

    public string FirstName { get; private set; } = null!;
    public string LastName { get; private set; } = null!;
    public bool IsActive { get; private set; } = true;
    public DateTime CreatedAtUtc { get; private set; }
    public bool IsDeleted { get; private set; }
    public DateTime? DeletedAtUtc { get; private set; }

    private readonly List<UserRole> _userRoles = [];
    public IReadOnlyList<UserRole> UserRoles => _userRoles;

    private readonly List<RefreshToken> _refreshTokens = [];
    public IReadOnlyList<RefreshToken> RefreshTokens => _refreshTokens;

    private readonly List<ExternalLogin> _externalLogins = [];
    public IReadOnlyList<ExternalLogin> ExternalLogins => _externalLogins;

    private User() { } // EF Core

    public static User CreateWithPassword(TenantId tenantId, EmailAddress email, string passwordHash, string firstName, string lastName) =>
        new()
        {
            Id = UserId.New(),
            TenantId = tenantId,
            Email = email,
            PasswordHash = passwordHash,
            FirstName = firstName,
            LastName = lastName,
            CreatedAtUtc = DateTime.UtcNow,
        };

    public static User CreateFromExternalProvider(TenantId tenantId, EmailAddress email, string firstName, string lastName) =>
        new()
        {
            Id = UserId.New(),
            TenantId = tenantId,
            Email = email,
            PasswordHash = null,
            FirstName = firstName,
            LastName = lastName,
            CreatedAtUtc = DateTime.UtcNow,
        };

    public void AssignRole(Role role)
    {
        if (_userRoles.Any(ur => ur.RoleId == role.Id))
        {
            return;
        }

        _userRoles.Add(new UserRole { UserId = Id, Role = role, RoleId = role.Id });
    }

    public void AddExternalLogin(string provider, string providerKey) =>
        _externalLogins.Add(new ExternalLogin { UserId = Id, TenantId = TenantId, Provider = provider, ProviderKey = providerKey });

    public RefreshToken IssueRefreshToken(string tokenHash, TimeSpan lifetime)
    {
        var token = new RefreshToken
        {
            UserId = Id,
            TokenHash = tokenHash,
            ExpiresAtUtc = DateTime.UtcNow.Add(lifetime),
        };
        _refreshTokens.Add(token);
        return token;
    }

    public void Deactivate() => IsActive = false;

    public void MarkDeleted()
    {
        IsDeleted = true;
        DeletedAtUtc = DateTime.UtcNow;
    }
}
