using Microsoft.EntityFrameworkCore;
using SupportHub.Api.Application.Abstractions;
using SupportHub.Api.Domain.Entities.Identity;
using SupportHub.Api.Domain.ValueObjects;
using SupportHub.Api.Infrastructure.Persistence;

namespace SupportHub.Api.Infrastructure.Identity;

/// <summary>
/// The one piece of the whole SSO feature that's genuinely testable without a real Google/
/// GitHub/Keycloak account - given a set of claims (the shape any of those providers would hand
/// back after a real OAuth round trip) plus the tenant the sign-in is for, this is pure
/// account-linking logic against our own database. Deliberately separated from AuthController's
/// challenge/callback endpoints so it's testable without simulating a browser OAuth redirect.
/// </summary>
public class ExternalLoginService(SupportHubDbContext db) : IExternalLoginService
{
    public async Task<User> LinkOrProvisionUserAsync(
        TenantId tenantId, string provider, string providerKey, string? email, string? firstName, string? lastName,
        CancellationToken cancellationToken)
    {
        var existingLink = await db.ExternalLogins
            .Include(el => el.User).ThenInclude(u => u.UserRoles).ThenInclude(ur => ur.Role).ThenInclude(r => r.RolePermissions)
            .ThenInclude(rp => rp.Permission)
            .FirstOrDefaultAsync(el => el.Provider == provider && el.ProviderKey == providerKey && el.TenantId == tenantId, cancellationToken);

        if (existingLink is not null)
        {
            return existingLink.User;
        }

        // GitHub in particular can hand back no email at all (a private-email account without the
        // "user:email" scope) - a synthetic placeholder here, not null, since User.Email is a
        // validated, non-null value object.
        var resolvedEmail = new EmailAddress(string.IsNullOrWhiteSpace(email) ? $"{provider.ToLowerInvariant()}-{providerKey}@external.invalid" : email);

        // Compares the whole converted EmailAddress, not .Value off of it - see AuthController's
        // identical fix for why: SQL Server's query translator cannot translate a WHERE predicate
        // that reaches into a converted value object's own property.
        var userToLink = await db.Users
            .Include(u => u.UserRoles).ThenInclude(ur => ur.Role).ThenInclude(r => r.RolePermissions)
            .ThenInclude(rp => rp.Permission)
            .FirstOrDefaultAsync(u => u.Email == resolvedEmail, cancellationToken);

        if (userToLink is null)
        {
            // Include RolePermissions so IssueTokensAsync can read ur.Role.RolePermissions off
            // this same tracked instance with no further query.
            var defaultRole = await db.Roles.Include(r => r.RolePermissions)
                .FirstOrDefaultAsync(r => r.Name == IdentitySeeder.DefaultSignupRole, cancellationToken)
                ?? throw new InvalidOperationException($"Default '{IdentitySeeder.DefaultSignupRole}' role is not seeded yet.");

            userToLink = User.CreateFromExternalProvider(
                tenantId,
                resolvedEmail,
                string.IsNullOrWhiteSpace(firstName) ? "Unknown" : firstName,
                string.IsNullOrWhiteSpace(lastName) ? provider : lastName);
            userToLink.AssignRole(defaultRole);
            db.Users.Add(userToLink);
        }

        userToLink.AddExternalLogin(provider, providerKey);

        await db.SaveChangesAsync(cancellationToken);
        return userToLink;
    }
}
