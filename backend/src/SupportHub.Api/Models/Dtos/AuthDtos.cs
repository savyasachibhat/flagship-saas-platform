using System.ComponentModel.DataAnnotations;

namespace SupportHub.Api.Models.Dtos;

public record RegisterUserRequest(
    [Required, EmailAddress] string Email,
    [Required, MinLength(8)] string Password,
    [Required] string FirstName,
    [Required] string LastName);

public record LoginRequest(
    [Required, EmailAddress] string Email,
    [Required] string Password);

public record RefreshRequest([Required] string RefreshToken);

public record RevokeRequest([Required] string RefreshToken);

public record AuthResponse(string AccessToken, DateTime AccessTokenExpiresAtUtc, string RefreshToken);

public record UserResponse(Guid Id, string Email, string FirstName, string LastName, bool IsActive, IReadOnlyList<string> Roles);
