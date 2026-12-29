using System.Security.Claims;
using Microsoft.EntityFrameworkCore;
using SupportHub.Api.Authorization;
using SupportHub.Api.Domain.ValueObjects;
using SupportHub.Api.Infrastructure.Caching;
using SupportHub.Api.Infrastructure.Persistence;
using SupportHub.Api.Infrastructure.Tenancy;

namespace SupportHub.Api.Middleware;

/// <summary>
/// Resolves the tenant for this request and sets it on CurrentTenantService before anything
/// downstream touches the database - SupportHubDbContext's global query filters read that value
/// for every query for the rest of the request.
///
/// Two different sources, depending on the path, and this split is a real security boundary, not
/// a convenience:
///   - /api/auth/* (register/login/refresh/revoke/external-login) still trusts the client-
///     supplied X-Tenant-Slug header, because there is no JWT yet at this point in the flow -
///     that's the entire reason those endpoints exist.
///   - Every other, [Authorize]-protected endpoint derives tenant EXCLUSIVELY from the signed
///     JWT's tenant_id claim. A client-suppliable header is never trusted for tenant identity
///     here - otherwise a caller could present a valid JWT for Tenant A alongside an
///     X-Tenant-Slug header for Tenant B and read/write Tenant B's data. This runs after
///     UseAuthentication() specifically so context.User is already populated from the bearer
///     token by the time this middleware inspects it.
/// </summary>
public sealed class TenantResolutionMiddleware(RequestDelegate next)
{
    public const string TenantSlugHeaderName = "X-Tenant-Slug";
    public const string UserNameHeaderName = "X-User-Name";

    // Tenants have no update/rename endpoint - effectively immutable once created - so a TTL
    // alone is a safe invalidation story with no explicit cache-busting needed anywhere.
    private static readonly TimeSpan TenantCacheTtl = TimeSpan.FromMinutes(10);

    // Platform-level endpoints that run before any tenant exists, or that genuinely don't need
    // one - /api/webhooks is Stripe calling back server-to-server, with no JWT and no tenant
    // header of any kind; see BillingWebhookService's own doc comment for how that lookup stays
    // safe without a resolved tenant.
    private static readonly string[] TenantExemptPathPrefixes = ["/health", "/swagger", "/api/tenants", "/api/webhooks", "/hangfire"];

    // Pre-authentication endpoints - see this class's own doc comment for why these still trust
    // the header instead of a JWT claim.
    private static readonly string[] AuthHeaderBasedPathPrefixes = ["/api/auth"];

    public async Task InvokeAsync(
        HttpContext context, SupportHubDbContext db, CurrentTenantService currentTenant, CurrentUserService currentUser, ITenantLookupCache tenantCache)
    {
        if (TenantExemptPathPrefixes.Any(prefix => context.Request.Path.StartsWithSegments(prefix)))
        {
            await next(context);
            return;
        }

        if (AuthHeaderBasedPathPrefixes.Any(prefix => context.Request.Path.StartsWithSegments(prefix)))
        {
            currentUser.Set(context.Request.Headers[UserNameHeaderName].FirstOrDefault() ?? "anonymous");
            await ResolveFromHeaderAsync(context, db, currentTenant, tenantCache);
            return;
        }

        if (context.User.Identity?.IsAuthenticated == true)
        {
            var tenantIdClaim = context.User.FindFirst(ClaimTypesExtensions.TenantId)?.Value;
            if (Guid.TryParse(tenantIdClaim, out var tenantGuid))
            {
                currentTenant.Set(new TenantId(tenantGuid));
            }

            var email = context.User.FindFirst(ClaimTypes.Email)?.Value;
            currentUser.Set(email ?? "unknown");
        }
        else
        {
            currentUser.Set("anonymous");
            // CurrentTenantService stays unset - every tenant-scoped query filter fails closed
            // (matches nothing) rather than matching every tenant's rows. [Authorize] on each
            // controller/action is what actually produces the 401 for an unauthenticated caller;
            // this just guarantees that even a bug in an [Authorize] attribute can't leak data.
        }

        await next(context);
    }

    private async Task ResolveFromHeaderAsync(HttpContext context, SupportHubDbContext db, CurrentTenantService currentTenant, ITenantLookupCache tenantCache)
    {
        var slug = context.Request.Headers[TenantSlugHeaderName].FirstOrDefault();
        if (string.IsNullOrWhiteSpace(slug))
        {
            context.Response.StatusCode = StatusCodes.Status400BadRequest;
            await context.Response.WriteAsJsonAsync(new { error = $"Missing required '{TenantSlugHeaderName}' header." });
            return;
        }

        var normalizedSlug = slug.ToLowerInvariant();

        // Cache-aside: this lookup runs on every single pre-auth request (register/login/
        // refresh/revoke/external-login), making it the hottest read path in the API.
        var cached = await tenantCache.GetAsync(normalizedSlug);
        Guid tenantGuid;
        if (cached is not null)
        {
            tenantGuid = cached.Id;
        }
        else
        {
            var tenant = await db.Tenants.FirstOrDefaultAsync(t => t.Slug == normalizedSlug);
            if (tenant is null)
            {
                context.Response.StatusCode = StatusCodes.Status404NotFound;
                await context.Response.WriteAsJsonAsync(new { error = $"No tenant found for slug '{slug}'." });
                return;
            }

            tenantGuid = tenant.Id.Value;
            await tenantCache.SetAsync(normalizedSlug, new CachedTenant(tenantGuid, normalizedSlug), TenantCacheTtl);
        }

        currentTenant.Set(new TenantId(tenantGuid));
        await next(context);
    }
}
