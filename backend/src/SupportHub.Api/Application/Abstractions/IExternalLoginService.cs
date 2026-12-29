using SupportHub.Api.Domain.Entities.Identity;
using SupportHub.Api.Domain.ValueObjects;

namespace SupportHub.Api.Application.Abstractions;

public interface IExternalLoginService
{
    Task<User> LinkOrProvisionUserAsync(
        TenantId tenantId, string provider, string providerKey, string? email, string? firstName, string? lastName,
        CancellationToken cancellationToken);
}
