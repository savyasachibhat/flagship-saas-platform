using System.Security.Claims;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using SupportHub.Api.Application.Abstractions;
using SupportHub.Api.Authorization;
using IdentityUser = SupportHub.Api.Domain.Entities.Identity.User;
using SupportHub.Api.Domain.ValueObjects;
using SupportHub.Api.Infrastructure.Identity;
using SupportHub.Api.Infrastructure.Persistence;
using SupportHub.Api.Models.Dtos;

namespace SupportHub.Api.Controllers;

/// <summary>
/// Every action here is reached via TenantResolutionMiddleware's header-based path (see its
/// AuthHeaderBasedPathPrefixes) - there is no JWT yet to derive a tenant from at register/login
/// time, so the client-supplied X-Tenant-Slug header is still trusted for these specific
/// endpoints. Every OTHER controller in this API derives tenant exclusively from the JWT once
/// one exists - see TenantResolutionMiddleware's own doc comment for why that split is safe.
/// </summary>
[ApiController]
[Route("api/auth")]
public class AuthController(
    SupportHubDbContext db, ICurrentTenantService currentTenant, IPasswordHasher passwordHasher,
    ITokenService tokenService, IExternalLoginService externalLoginService)
    : ControllerBase
{
    [HttpGet("external-login/{provider}")]
    public IActionResult ExternalLogin(string provider)
    {
        var redirectUrl = Url.Action(nameof(ExternalLoginCallback), "Auth");
        return Challenge(new AuthenticationProperties { RedirectUri = redirectUrl }, provider);
    }

    [HttpGet("external-login-callback")]
    public async Task<ActionResult<AuthResponse>> ExternalLoginCallback(CancellationToken cancellationToken)
    {
        if (currentTenant.TenantId is not { } tenantId)
        {
            return Problem(title: "No tenant resolved", statusCode: StatusCodes.Status400BadRequest);
        }

        var authenticateResult = await HttpContext.AuthenticateAsync(AuthSchemes.ExternalCookie);
        if (!authenticateResult.Succeeded || authenticateResult.Principal is null)
        {
            return Unauthorized(new { message = "External sign-in failed or was cancelled." });
        }

        authenticateResult.Properties.Items.TryGetValue(".AuthScheme", out var provider);
        var providerKey = authenticateResult.Principal.FindFirstValue(ClaimTypes.NameIdentifier);

        if (provider is null || providerKey is null)
        {
            return BadRequest(new { message = "The external provider did not return an account identifier." });
        }

        var email = authenticateResult.Principal.FindFirstValue(ClaimTypes.Email);
        var firstName = authenticateResult.Principal.FindFirstValue(ClaimTypes.GivenName);
        var lastName = authenticateResult.Principal.FindFirstValue(ClaimTypes.Surname);

        var user = await externalLoginService.LinkOrProvisionUserAsync(tenantId, provider, providerKey, email, firstName, lastName, cancellationToken);

        await HttpContext.SignOutAsync(AuthSchemes.ExternalCookie);

        if (!user.IsActive)
        {
            return Unauthorized(new { message = "This account has been deactivated." });
        }

        return await IssueTokensAsync(user, tenantId);
    }

    [HttpPost("register")]
    public async Task<ActionResult<UserResponse>> Register(RegisterUserRequest request, CancellationToken cancellationToken)
    {
        if (currentTenant.TenantId is not { } tenantId)
        {
            return Problem(title: "No tenant resolved", statusCode: StatusCodes.Status400BadRequest);
        }

        EmailAddress email;
        try
        {
            email = new EmailAddress(request.Email);
        }
        catch (ArgumentException ex)
        {
            return Problem(title: "Invalid email", detail: ex.Message, statusCode: StatusCodes.Status400BadRequest);
        }

        // Comparing the whole converted EmailAddress, not u.Email.Value - SQL Server's query
        // translator genuinely cannot translate a WHERE predicate that reaches into a converted
        // value object's own property (confirmed live: it works fine in a SELECT projection, but
        // throws "could not be translated" here), only a comparison against the converted type
        // itself, which EF's registered HasConversion already knows how to turn into SQL.
        if (await db.Users.AnyAsync(u => u.Email == email, cancellationToken))
        {
            return Conflict(new { message = "An account with this email already exists for this tenant." });
        }

        // The global query filter already scopes this count to the current tenant (see
        // SupportHubDbContext) - the very first person to register for a brand new tenant
        // becomes its admin; everyone after that gets the default Agent role. A real product
        // would instead let an existing TenantAdmin invite teammates explicitly; self-service
        // "whoever shows up second is just an Agent" is a deliberate scope simplification.
        var isFirstUserInTenant = !await db.Users.AnyAsync(cancellationToken);
        var roleName = isFirstUserInTenant ? IdentitySeeder.FirstUserInTenantRole : IdentitySeeder.DefaultSignupRole;

        var role = await db.Roles.FirstOrDefaultAsync(r => r.Name == roleName, cancellationToken);
        if (role is null)
        {
            return Problem($"Default '{roleName}' role is not seeded yet.", statusCode: StatusCodes.Status500InternalServerError);
        }

        var user = IdentityUser.CreateWithPassword(tenantId, email, passwordHasher.Hash(request.Password), request.FirstName, request.LastName);
        user.AssignRole(role);

        db.Users.Add(user);
        await db.SaveChangesAsync(cancellationToken);

        return CreatedAtAction(nameof(Register), new UserResponse(user.Id.Value, user.Email.Value, user.FirstName, user.LastName, user.IsActive, [roleName]));
    }

    [HttpPost("login")]
    public async Task<ActionResult<AuthResponse>> Login(LoginRequest request, CancellationToken cancellationToken)
    {
        if (currentTenant.TenantId is not { } tenantId)
        {
            return Problem(title: "No tenant resolved", statusCode: StatusCodes.Status400BadRequest);
        }

        EmailAddress loginEmail;
        try
        {
            loginEmail = new EmailAddress(request.Email);
        }
        catch (ArgumentException)
        {
            return Unauthorized(new { message = "Invalid email or password." });
        }

        var user = await LoadUserWithAccessAsync(u => u.Email == loginEmail, cancellationToken);

        // user.PasswordHash is null for an account that has only ever signed in via an external
        // provider - there is no password to verify against, so this must fail the same way a
        // wrong password would.
        if (user is null || user.PasswordHash is null || !passwordHasher.Verify(request.Password, user.PasswordHash))
        {
            return Unauthorized(new { message = "Invalid email or password." });
        }

        if (!user.IsActive)
        {
            return Unauthorized(new { message = "This account has been deactivated." });
        }

        return await IssueTokensAsync(user, tenantId);
    }

    [HttpPost("refresh")]
    public async Task<ActionResult<AuthResponse>> Refresh(RefreshRequest request, CancellationToken cancellationToken)
    {
        if (currentTenant.TenantId is not { } tenantId)
        {
            return Problem(title: "No tenant resolved", statusCode: StatusCodes.Status400BadRequest);
        }

        var tokenHash = tokenService.HashToken(request.RefreshToken);
        var existingToken = await db.RefreshTokens.FirstOrDefaultAsync(t => t.TokenHash == tokenHash, cancellationToken);

        if (existingToken is null || !existingToken.IsActive)
        {
            return Unauthorized(new { message = "Refresh token is invalid, expired, or revoked." });
        }

        // db.Users is tenant-filtered - a refresh token presented alongside the wrong tenant's
        // X-Tenant-Slug header finds no user here (fails closed) even though the token row
        // itself was found above (RefreshToken isn't tenant-scoped, only its owning User is).
        var user = await LoadUserWithAccessAsync(u => u.Id == existingToken.UserId, cancellationToken);
        if (user is null || !user.IsActive)
        {
            return Unauthorized(new { message = "This account is no longer active." });
        }

        existingToken.Revoke();

        var result = await IssueTokensAsync(user, tenantId);

        existingToken.ReplacedByTokenHash = tokenService.HashToken(result.Value!.RefreshToken);
        await db.SaveChangesAsync(cancellationToken);

        return result;
    }

    [HttpPost("revoke")]
    public async Task<IActionResult> Revoke(RevokeRequest request, CancellationToken cancellationToken)
    {
        var tokenHash = tokenService.HashToken(request.RefreshToken);
        var existingToken = await db.RefreshTokens.FirstOrDefaultAsync(t => t.TokenHash == tokenHash, cancellationToken);

        if (existingToken is null || !existingToken.IsActive)
        {
            return NotFound(new { message = "Refresh token not found or already revoked." });
        }

        existingToken.Revoke();
        await db.SaveChangesAsync(cancellationToken);

        return NoContent();
    }

    private Task<IdentityUser?> LoadUserWithAccessAsync(System.Linq.Expressions.Expression<Func<IdentityUser, bool>> predicate, CancellationToken cancellationToken) =>
        db.Users
            .Include(u => u.UserRoles).ThenInclude(ur => ur.Role).ThenInclude(r => r.RolePermissions)
            .ThenInclude(rp => rp.Permission)
            .FirstOrDefaultAsync(predicate, cancellationToken);

    private async Task<ActionResult<AuthResponse>> IssueTokensAsync(IdentityUser user, TenantId tenantId)
    {
        var roles = user.UserRoles.Select(ur => ur.Role.Name).Distinct().ToList();
        var permissions = user.UserRoles
            .SelectMany(ur => ur.Role.RolePermissions.Select(rp => rp.Permission.Name))
            .Distinct()
            .ToList();

        var accessToken = tokenService.GenerateAccessToken(user, tenantId, roles, permissions);
        var rawRefreshToken = tokenService.GenerateRefreshToken();

        var refreshToken = user.IssueRefreshToken(tokenService.HashToken(rawRefreshToken), tokenService.RefreshTokenLifetime);
        db.RefreshTokens.Add(refreshToken);
        await db.SaveChangesAsync();

        return new AuthResponse(accessToken.Value, accessToken.ExpiresAtUtc, rawRefreshToken);
    }
}
