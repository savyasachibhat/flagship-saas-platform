namespace SupportHub.Api.Domain.Entities.Identity;

public class Permission
{
    public int Id { get; set; }

    // e.g. "tickets.read", "tickets.write", "tickets.delete"
    public required string Name { get; set; }

    public ICollection<RolePermission> RolePermissions { get; set; } = [];
}
