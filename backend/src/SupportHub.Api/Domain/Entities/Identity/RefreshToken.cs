using SupportHub.Api.Domain.ValueObjects;

namespace SupportHub.Api.Domain.Entities.Identity;

public class RefreshToken
{
    public int Id { get; set; }

    // SHA-256 hash of the raw token; the raw value is only ever returned to the client, never stored.
    public required string TokenHash { get; set; }

    public UserId UserId { get; set; }
    public User User { get; set; } = null!;

    public DateTime ExpiresAtUtc { get; set; }
    public DateTime CreatedAtUtc { get; set; } = DateTime.UtcNow;
    public DateTime? RevokedAtUtc { get; set; }
    public string? ReplacedByTokenHash { get; set; }

    public bool IsActive => RevokedAtUtc is null && DateTime.UtcNow < ExpiresAtUtc;

    public void Revoke(string? replacedByTokenHash = null)
    {
        RevokedAtUtc = DateTime.UtcNow;
        ReplacedByTokenHash = replacedByTokenHash;
    }
}
