using Microsoft.AspNetCore.Authorization;

namespace SupportHub.Api.Authorization;

public class PermissionRequirement(string permission) : IAuthorizationRequirement
{
    public string Permission { get; } = permission;
}
