using SupportHub.Api.Domain.Entities.Identity;
using SupportHub.Api.Domain.ValueObjects;

namespace SupportHub.Api.Application.Abstractions;

public record AccessToken(string Value, DateTime ExpiresAtUtc);

public interface ITokenService
{
    TimeSpan RefreshTokenLifetime { get; }

    AccessToken GenerateAccessToken(User user, TenantId tenantId, IReadOnlyList<string> roles, IReadOnlyList<string> permissions);

    string GenerateRefreshToken();

    string HashToken(string rawToken);
}
