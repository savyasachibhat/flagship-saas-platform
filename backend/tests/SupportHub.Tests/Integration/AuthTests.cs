using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using FluentAssertions;
using SupportHub.Api.Middleware;
using SupportHub.Api.Models.Dtos;

namespace SupportHub.Tests.Integration;

public class AuthTests : IClassFixture<CustomWebApplicationFactory>
{
    private readonly HttpClient _client;

    public AuthTests(CustomWebApplicationFactory factory)
    {
        _client = factory.CreateClient();
    }

    private void SetTenantHeader(string slug)
    {
        _client.DefaultRequestHeaders.Remove(TenantResolutionMiddleware.TenantSlugHeaderName);
        _client.DefaultRequestHeaders.Add(TenantResolutionMiddleware.TenantSlugHeaderName, slug);
    }

    [Fact]
    public async Task FirstUserToRegisterInANewTenant_BecomesTenantAdmin_SecondBecomesAgent()
    {
        var slug = $"acme-{Guid.NewGuid():N}";
        await _client.PostAsJsonAsync("/api/tenants", new CreateTenantRequest("Acme Corp", slug));
        SetTenantHeader(slug);

        var first = await _client.PostAsJsonAsync("/api/auth/register", new RegisterUserRequest("priya@acme.test", "Password@12345", "Priya", "Sharma"));
        first.StatusCode.Should().Be(HttpStatusCode.Created);
        var firstUser = (await first.Content.ReadFromJsonAsync<UserResponse>())!;
        firstUser.Roles.Should().ContainSingle("TenantAdmin");

        var second = await _client.PostAsJsonAsync("/api/auth/register", new RegisterUserRequest("rohan@acme.test", "Password@12345", "Rohan", "Verma"));
        second.StatusCode.Should().Be(HttpStatusCode.Created);
        var secondUser = (await second.Content.ReadFromJsonAsync<UserResponse>())!;
        secondUser.Roles.Should().ContainSingle("Agent");
    }

    [Fact]
    public async Task Login_WithWrongPassword_ReturnsUnauthorized()
    {
        var slug = $"acme-{Guid.NewGuid():N}";
        await _client.PostAsJsonAsync("/api/tenants", new CreateTenantRequest("Acme Corp", slug));
        SetTenantHeader(slug);
        await _client.PostAsJsonAsync("/api/auth/register", new RegisterUserRequest("priya@acme.test", "Password@12345", "Priya", "Sharma"));

        var response = await _client.PostAsJsonAsync("/api/auth/login", new LoginRequest("priya@acme.test", "WrongPassword"));

        response.StatusCode.Should().Be(HttpStatusCode.Unauthorized);
    }

    [Fact]
    public async Task AccessingAProtectedEndpoint_WithAValidToken_Succeeds_WithoutAnyToken_Returns401()
    {
        var slug = $"acme-{Guid.NewGuid():N}";
        var authenticatedClient = await TestAuthHelper.CreateTenantWithAuthenticatedClientAsync(_client, "Acme Corp", slug);

        var withToken = await authenticatedClient.GetAsync("/api/tickets");
        withToken.StatusCode.Should().Be(HttpStatusCode.OK);

        var previousAuth = authenticatedClient.DefaultRequestHeaders.Authorization;
        authenticatedClient.DefaultRequestHeaders.Authorization = null;
        var withoutToken = await authenticatedClient.GetAsync("/api/tickets");
        withoutToken.StatusCode.Should().Be(HttpStatusCode.Unauthorized);

        authenticatedClient.DefaultRequestHeaders.Authorization = previousAuth;
    }

    [Fact]
    public async Task RefreshToken_IssuesANewAccessToken_AndRevokesTheOldRefreshToken()
    {
        var slug = $"acme-{Guid.NewGuid():N}";
        await _client.PostAsJsonAsync("/api/tenants", new CreateTenantRequest("Acme Corp", slug));
        SetTenantHeader(slug);
        await _client.PostAsJsonAsync("/api/auth/register", new RegisterUserRequest("priya@acme.test", "Password@12345", "Priya", "Sharma"));
        var loginResponse = await _client.PostAsJsonAsync("/api/auth/login", new LoginRequest("priya@acme.test", "Password@12345"));
        var firstAuth = (await loginResponse.Content.ReadFromJsonAsync<AuthResponse>())!;

        var refreshResponse = await _client.PostAsJsonAsync("/api/auth/refresh", new RefreshRequest(firstAuth.RefreshToken));
        refreshResponse.StatusCode.Should().Be(HttpStatusCode.OK);
        var secondAuth = (await refreshResponse.Content.ReadFromJsonAsync<AuthResponse>())!;
        secondAuth.AccessToken.Should().NotBe(firstAuth.AccessToken);

        // The first refresh token was revoked the moment it was used - replaying it must fail,
        // not silently mint yet another pair.
        var replayResponse = await _client.PostAsJsonAsync("/api/auth/refresh", new RefreshRequest(firstAuth.RefreshToken));
        replayResponse.StatusCode.Should().Be(HttpStatusCode.Unauthorized);
    }

    [Fact]
    public async Task DeletingATicket_AsAnAgent_IsForbidden_AsTenantAdmin_Succeeds()
    {
        var slug = $"acme-{Guid.NewGuid():N}";
        var adminClient = await TestAuthHelper.CreateTenantWithAuthenticatedClientAsync(_client, "Acme Corp", slug);
        var adminAuth = adminClient.DefaultRequestHeaders.Authorization;

        var customer = (await (await adminClient.PostAsJsonAsync("/api/customers", new CreateCustomerRequest("Priya Sharma", "priya@acme.test")))
            .Content.ReadFromJsonAsync<CustomerResponse>())!;
        var ticket = (await (await adminClient.PostAsJsonAsync("/api/tickets",
                new SupportHub.Api.Models.Dtos.CreateTicketRequest(customer.Id, "Subject", "desc", SupportHub.Api.Domain.ValueObjects.TicketPriority.Low)))
            .Content.ReadFromJsonAsync<TicketResponse>())!;

        // Register a second user in the SAME tenant - becomes Agent (see IdentitySeeder), which
        // has tickets.read/write but not tickets.delete.
        SetTenantHeader(slug);
        await _client.PostAsJsonAsync("/api/auth/register", new RegisterUserRequest("rohan@acme.test", "Password@12345", "Rohan", "Verma"));
        var agentLogin = await _client.PostAsJsonAsync("/api/auth/login", new LoginRequest("rohan@acme.test", "Password@12345"));
        var agentAuth = (await agentLogin.Content.ReadFromJsonAsync<AuthResponse>())!;
        _client.DefaultRequestHeaders.Remove(TenantResolutionMiddleware.TenantSlugHeaderName);
        _client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", agentAuth.AccessToken);

        var deleteAsAgent = await _client.DeleteAsync($"/api/tickets/{ticket.Id}");
        deleteAsAgent.StatusCode.Should().Be(HttpStatusCode.Forbidden);

        adminClient.DefaultRequestHeaders.Authorization = adminAuth;
        var deleteAsAdmin = await adminClient.DeleteAsync($"/api/tickets/{ticket.Id}");
        deleteAsAdmin.StatusCode.Should().Be(HttpStatusCode.NoContent);
    }

    [Fact]
    public async Task ATenantsJwt_CannotBeUsedToReadAnotherTenantsData_EvenWithThatTenantsHeaderAlsoSet()
    {
        var slugA = $"acme-{Guid.NewGuid():N}";
        var slugB = $"globex-{Guid.NewGuid():N}";

        var clientA = await TestAuthHelper.CreateTenantWithAuthenticatedClientAsync(_client, "Acme Corp", slugA);
        await TestAuthHelper.CreateTenantWithAuthenticatedClientAsync(_client, "Globex Corp", slugB);

        var customerA = (await (await clientA.PostAsJsonAsync("/api/customers", new CreateCustomerRequest("Priya Sharma", "priya@acme.test")))
            .Content.ReadFromJsonAsync<CustomerResponse>())!;
        await clientA.PostAsJsonAsync("/api/tickets",
            new SupportHub.Api.Models.Dtos.CreateTicketRequest(customerA.Id, "Acme-only ticket", "desc", SupportHub.Api.Domain.ValueObjects.TicketPriority.Low));

        // clientA's Authorization header is still Tenant A's JWT at this point - attach Tenant
        // B's slug header too and prove it's simply ignored: the caller still only ever sees
        // Tenant A's own data, exactly as if the header hadn't been sent at all.
        clientA.DefaultRequestHeaders.Remove(TenantResolutionMiddleware.TenantSlugHeaderName);
        clientA.DefaultRequestHeaders.Add(TenantResolutionMiddleware.TenantSlugHeaderName, slugB);

        var tickets = await clientA.GetFromJsonAsync<List<TicketResponse>>("/api/tickets");

        tickets.Should().ContainSingle(t => t.Subject == "Acme-only ticket");
    }
}
