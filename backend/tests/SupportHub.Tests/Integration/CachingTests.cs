using System.Net;
using System.Net.Http.Json;
using FluentAssertions;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using SupportHub.Api.Infrastructure.Persistence;
using SupportHub.Api.Middleware;
using SupportHub.Api.Models.Dtos;

namespace SupportHub.Tests.Integration;

/// <summary>
/// Proves the cache is actually being read, not just that nothing broke with it wired in - the
/// strongest version of that proof is deleting the underlying row directly from the database
/// *after* the first call (which populates the cache) and confirming a second call still
/// succeeds, because it's served from the cache instead of ever reaching the database again.
/// </summary>
public class CachingTests : IClassFixture<CustomWebApplicationFactory>
{
    private readonly CustomWebApplicationFactory _factory;
    private readonly HttpClient _client;

    public CachingTests(CustomWebApplicationFactory factory)
    {
        _factory = factory;
        _client = factory.CreateClient();
    }

    [Fact]
    public async Task TenantLookup_IsCached_LoginStillSucceedsAfterTheTenantRowIsDeletedFromTheDatabase()
    {
        var slug = $"acme-{Guid.NewGuid():N}";
        await _client.PostAsJsonAsync("/api/tenants", new CreateTenantRequest("Acme Corp", slug));
        _client.DefaultRequestHeaders.Add(TenantResolutionMiddleware.TenantSlugHeaderName, slug);

        await _client.PostAsJsonAsync("/api/auth/register", new RegisterUserRequest("priya@acme.test", "Password@12345", "Priya", "Sharma"));
        // The register call above already resolved and cached this tenant's slug - login below
        // reuses that cache entry rather than looking the tenant up again.
        var firstLogin = await _client.PostAsJsonAsync("/api/auth/login", new LoginRequest("priya@acme.test", "Password@12345"));
        firstLogin.StatusCode.Should().Be(HttpStatusCode.OK);

        using (var scope = _factory.Services.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<SupportHubDbContext>();
            var tenant = await db.Tenants.FirstAsync(t => t.Slug == slug);
            db.Tenants.Remove(tenant);
            await db.SaveChangesAsync();
        }

        // If tenant resolution hit the database again here, this would 404 ("No tenant found") -
        // the row is genuinely gone. Succeeding proves the cached entry was served instead.
        var secondLogin = await _client.PostAsJsonAsync("/api/auth/login", new LoginRequest("priya@acme.test", "Password@12345"));

        secondLogin.StatusCode.Should().Be(HttpStatusCode.OK);
    }

    [Fact]
    public async Task UnknownTenantSlug_IsNotCached_StillReturns404EveryTime()
    {
        var unknownSlug = $"does-not-exist-{Guid.NewGuid():N}";
        _client.DefaultRequestHeaders.Add(TenantResolutionMiddleware.TenantSlugHeaderName, unknownSlug);

        var first = await _client.PostAsJsonAsync("/api/auth/login", new LoginRequest("nobody@nowhere.test", "whatever"));
        var second = await _client.PostAsJsonAsync("/api/auth/login", new LoginRequest("nobody@nowhere.test", "whatever"));

        first.StatusCode.Should().Be(HttpStatusCode.NotFound);
        second.StatusCode.Should().Be(HttpStatusCode.NotFound);
    }

    [Fact]
    public async Task PlanCatalog_IsCached_StillReturnsThePlansAfterTheyAreDeletedFromTheDatabase()
    {
        var client = await TestAuthHelper.CreateTenantWithAuthenticatedClientAsync(_client, "Acme Corp", $"acme-{Guid.NewGuid():N}");

        var firstFetch = await client.GetFromJsonAsync<List<PlanResponse>>("/api/billing/plans");
        firstFetch.Should().HaveCount(2);

        using (var scope = _factory.Services.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<SupportHubDbContext>();
            db.SubscriptionPlans.RemoveRange(db.SubscriptionPlans);
            await db.SaveChangesAsync();
        }

        // If this hit the database again, it would now return an empty list - the rows are
        // genuinely gone. Still returning both plans proves the cached catalog was served.
        var secondFetch = await client.GetFromJsonAsync<List<PlanResponse>>("/api/billing/plans");

        secondFetch.Should().HaveCount(2);
    }
}
