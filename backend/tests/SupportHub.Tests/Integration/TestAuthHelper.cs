using System.Net.Http.Headers;
using System.Net.Http.Json;
using SupportHub.Api.Middleware;
using SupportHub.Api.Models.Dtos;

namespace SupportHub.Tests.Integration;

/// <summary>
/// Since every business endpoint now derives tenant exclusively from a signed JWT (see
/// TenantResolutionMiddleware's own doc comment for why), every integration test that exercises
/// a protected endpoint needs a real, logged-in user, not just a tenant header. This creates a
/// brand new tenant, registers its first user (who automatically becomes TenantAdmin - see
/// AuthController.Register), logs in, and leaves the given HttpClient with a Bearer token
/// attached - one call per NEW tenant, mirroring how ClientFor(slug) used to be one call per
/// tenant before auth existed.
/// </summary>
public static class TestAuthHelper
{
    public const string DefaultPassword = "Password@12345";

    public static async Task<HttpClient> CreateTenantWithAuthenticatedClientAsync(
        HttpClient client, string tenantName, string tenantSlug, string roleHint = "admin")
    {
        var tenantResponse = await client.PostAsJsonAsync("/api/tenants", new CreateTenantRequest(tenantName, tenantSlug));
        tenantResponse.EnsureSuccessStatusCode();

        client.DefaultRequestHeaders.Remove(TenantResolutionMiddleware.TenantSlugHeaderName);
        client.DefaultRequestHeaders.Add(TenantResolutionMiddleware.TenantSlugHeaderName, tenantSlug);

        var email = $"{roleHint}-{Guid.NewGuid():N}@{tenantSlug}.test";
        var registerResponse = await client.PostAsJsonAsync("/api/auth/register", new RegisterUserRequest(email, DefaultPassword, "Test", "User"));
        registerResponse.EnsureSuccessStatusCode();

        var loginResponse = await client.PostAsJsonAsync("/api/auth/login", new LoginRequest(email, DefaultPassword));
        loginResponse.EnsureSuccessStatusCode();
        var auth = (await loginResponse.Content.ReadFromJsonAsync<AuthResponse>())!;

        // Tenant now comes exclusively from the JWT for every endpoint this client calls from
        // here on - the header is removed, not just left stale, so a test can't accidentally
        // pass only because the header happened to still be sitting there.
        client.DefaultRequestHeaders.Remove(TenantResolutionMiddleware.TenantSlugHeaderName);
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", auth.AccessToken);
        return client;
    }
}
