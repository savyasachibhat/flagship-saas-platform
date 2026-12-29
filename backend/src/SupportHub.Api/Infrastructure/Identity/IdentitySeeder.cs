using Microsoft.EntityFrameworkCore;
using SupportHub.Api.Authorization;
using SupportHub.Api.Domain.Entities.Identity;
using SupportHub.Api.Infrastructure.Persistence;

namespace SupportHub.Api.Infrastructure.Identity;

/// <summary>
/// Seeds the shared Role/Permission catalog (not tenant-scoped - every tenant's users pick from
/// the same three roles). Runs on every startup, including Testing, since user registration
/// assigns roles by name and would fail with "role not seeded yet" otherwise.
/// </summary>
public static class IdentitySeeder
{
    public const string DefaultSignupRole = "Agent";
    public const string FirstUserInTenantRole = "TenantAdmin";

    public static readonly string[] RoleNames = [FirstUserInTenantRole, "Agent", "Viewer"];

    private static readonly Dictionary<string, string[]> RolePermissionMap = new()
    {
        ["TenantAdmin"] = Permissions.All,
        ["Agent"] = [Permissions.TicketsRead, Permissions.TicketsWrite, Permissions.CustomersRead, Permissions.CustomersWrite],
        ["Viewer"] = [Permissions.TicketsRead, Permissions.CustomersRead],
    };

    public static async Task SeedAsync(SupportHubDbContext db)
    {
        foreach (var roleName in RoleNames)
        {
            if (!await db.Roles.AnyAsync(r => r.Name == roleName))
            {
                db.Roles.Add(new Role { Name = roleName });
            }
        }

        foreach (var permissionName in Permissions.All)
        {
            if (!await db.Permissions.AnyAsync(p => p.Name == permissionName))
            {
                db.Permissions.Add(new Permission { Name = permissionName });
            }
        }

        await db.SaveChangesAsync();

        foreach (var (roleName, permissionNames) in RolePermissionMap)
        {
            var role = await db.Roles.Include(r => r.RolePermissions).FirstAsync(r => r.Name == roleName);
            foreach (var permissionName in permissionNames)
            {
                // Looked up straight from the database rather than db.Permissions.Local - a
                // permission that already existed before this call isn't tracked in Local,
                // which used to throw "Sequence contains no matching element" on a re-seed.
                var permission = await db.Permissions.FirstAsync(p => p.Name == permissionName);
                if (!role.RolePermissions.Any(rp => rp.PermissionId == permission.Id))
                {
                    role.RolePermissions.Add(new RolePermission { RoleId = role.Id, PermissionId = permission.Id });
                }
            }
        }

        await db.SaveChangesAsync();
    }
}
