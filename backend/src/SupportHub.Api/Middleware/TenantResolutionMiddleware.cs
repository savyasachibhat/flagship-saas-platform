using Microsoft.EntityFrameworkCore;
using SupportHub.Api.Infrastructure.Persistence;
using SupportHub.Api.Infrastructure.Tenancy;

namespace SupportHub.Api.Middleware;

/// <summary>
/// Resolves the tenant for this request from an X-Tenant-Slug header and sets it on
/// CurrentTenantService before anything downstream touches the database - SupportHubDbContext's
/// global query filters read that value for every query for the rest of the request. A real
/// production deployment would more likely resolve this from the request's subdomain
/// (acme.supporthub.example.com) rather than a header; a header is simpler to demo and test
/// with curl/Swagger without needing real DNS/subdomain routing set up locally - see this
/// project's README for the subdomain-based alternative and why a header was chosen for this
/// implementation instead.
/// </summary>
public sealed class TenantResolutionMiddleware(RequestDelegate next)
{
    public const string TenantSlugHeaderName = "X-Tenant-Slug";
    public const string UserNameHeaderName = "X-User-Name";

    // Platform-level endpoints that run before any tenant exists, or that genuinely don't need
    // one - a brand new tenant has to be created by *something* that isn't itself tenant-scoped.
    private static readonly string[] TenantExemptPathPrefixes = ["/health", "/swagger", "/api/tenants"];

    public async Task InvokeAsync(HttpContext context, SupportHubDbContext db, CurrentTenantService currentTenant, CurrentUserService currentUser)
    {
        currentUser.Set(context.Request.Headers[UserNameHeaderName].FirstOrDefault() ?? "anonymous");

        if (TenantExemptPathPrefixes.Any(prefix => context.Request.Path.StartsWithSegments(prefix)))
        {
            await next(context);
            return;
        }

        var slug = context.Request.Headers[TenantSlugHeaderName].FirstOrDefault();
        if (string.IsNullOrWhiteSpace(slug))
        {
            context.Response.StatusCode = StatusCodes.Status400BadRequest;
            await context.Response.WriteAsJsonAsync(new { error = $"Missing required '{TenantSlugHeaderName}' header." });
            return;
        }

        // IgnoreQueryFilters() isn't needed here - Tenant doesn't implement ITenantScoped, so no
        // filter applies to it in the first place (see SupportHubDbContext's OnModelCreating).
        var tenant = await db.Tenants.FirstOrDefaultAsync(t => t.Slug == slug.ToLowerInvariant());
        if (tenant is null)
        {
            context.Response.StatusCode = StatusCodes.Status404NotFound;
            await context.Response.WriteAsJsonAsync(new { error = $"No tenant found for slug '{slug}'." });
            return;
        }

        currentTenant.Set(tenant.Id);
        await next(context);
    }
}
