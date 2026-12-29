namespace SupportHub.Api.Domain.Entities.Identity;

/// <summary>
/// A shared, platform-wide catalog (not tenant-scoped) - every tenant's users pick from the
/// same role names (TenantAdmin/Agent/Viewer); what varies per user is which tenant they
/// belong to, via User.TenantId, not the role catalog itself.
/// </summary>
public class Role
{
    public int Id { get; set; }
    public required string Name { get; set; }

    public ICollection<UserRole> UserRoles { get; set; } = [];
    public ICollection<RolePermission> RolePermissions { get; set; } = [];
}
