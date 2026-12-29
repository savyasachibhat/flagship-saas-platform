using System.Net.Http.Json;
using FluentAssertions;
using SupportHub.Api.Domain.ValueObjects;
using SupportHub.Api.Middleware;
using SupportHub.Api.Models.Dtos;

namespace SupportHub.Tests.Integration;

public class GraphQLTests : IClassFixture<CustomWebApplicationFactory>
{
    private readonly HttpClient _client;

    public GraphQLTests(CustomWebApplicationFactory factory)
    {
        _client = factory.CreateClient();
    }

    private HttpClient ClientFor(string tenantSlug)
    {
        _client.DefaultRequestHeaders.Remove(TenantResolutionMiddleware.TenantSlugHeaderName);
        _client.DefaultRequestHeaders.Add(TenantResolutionMiddleware.TenantSlugHeaderName, tenantSlug);
        return _client;
    }

    private static async Task<HttpResponseMessage> PostGraphQLAsync(HttpClient client, string query) =>
        await client.PostAsJsonAsync("/graphql", new { query });

    [Fact]
    public async Task QueryingTickets_ReturnsExactlyTheFieldsRequested()
    {
        var slug = $"acme-{Guid.NewGuid():N}";
        await _client.PostAsJsonAsync("/api/tenants", new CreateTenantRequest("Acme Corp", slug));
        var client = ClientFor(slug);

        var customer = (await (await client.PostAsJsonAsync("/api/customers", new CreateCustomerRequest("Priya Sharma", "priya@acme.test")))
            .Content.ReadFromJsonAsync<CustomerResponse>())!;
        await client.PostAsJsonAsync("/api/tickets", new CreateTicketRequest(customer.Id, "Printer won't turn on", "desc", TicketPriority.Medium));

        var response = await PostGraphQLAsync(client, "{ tickets { subject status priority commentCount } }");
        var body = await response.Content.ReadAsStringAsync();

        body.Should().Contain("\"subject\":\"Printer won't turn on\"");
        body.Should().Contain("\"status\":\"Open\"");
        body.Should().Contain("\"commentCount\":0");
        // The real proof this is a flexible GraphQL query, not just a relabeled REST response -
        // fields that genuinely exist on TicketType (id, createdAtUtc, etc.) but weren't asked
        // for must not appear at all.
        body.Should().NotContain("createdAtUtc");
    }

    [Fact]
    public async Task QueryingTickets_FromAnotherTenant_NeverReturnsTheFirstTenantsData()
    {
        var slugA = $"acme-{Guid.NewGuid():N}";
        var slugB = $"globex-{Guid.NewGuid():N}";
        await _client.PostAsJsonAsync("/api/tenants", new CreateTenantRequest("Acme Corp", slugA));
        await _client.PostAsJsonAsync("/api/tenants", new CreateTenantRequest("Globex Corp", slugB));

        var clientA = ClientFor(slugA);
        var customerA = (await (await clientA.PostAsJsonAsync("/api/customers", new CreateCustomerRequest("Priya Sharma", "priya@acme.test")))
            .Content.ReadFromJsonAsync<CustomerResponse>())!;
        await clientA.PostAsJsonAsync("/api/tickets", new CreateTicketRequest(customerA.Id, "Acme-only ticket", "desc", TicketPriority.Low));

        var clientB = ClientFor(slugB);
        var response = await PostGraphQLAsync(clientB, "{ tickets { subject } }");
        var body = await response.Content.ReadAsStringAsync();

        body.Should().NotContain("Acme-only");
    }

    [Fact]
    public async Task QueryingWithNoTenantHeader_IsBlockedBeforeGraphQLEvenRuns()
    {
        var client = _client;
        client.DefaultRequestHeaders.Remove(TenantResolutionMiddleware.TenantSlugHeaderName);

        // Not a GraphQL-shaped error - TenantResolutionMiddleware runs before the GraphQL
        // endpoint at all (it has no exemption for /graphql), so this is the same plain 400 JSON
        // body every other non-exempt endpoint gets. Query.ResolveRequestScopedServices' own
        // "no tenant resolved" check is defense in depth for that middleware behavior changing
        // later, not something reachable through the current pipeline - this test documents
        // that reality instead of asserting a GraphQL-error shape that doesn't actually happen.
        var response = await PostGraphQLAsync(client, "{ tickets { subject } }");
        var body = await response.Content.ReadAsStringAsync();

        response.StatusCode.Should().Be(System.Net.HttpStatusCode.BadRequest);
        body.Should().Contain("Missing required").And.NotContain("\"errors\"");
    }
}
