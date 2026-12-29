using System.Net.Http.Json;
using FluentAssertions;
using SupportHub.Api.Domain.ValueObjects;
using SupportHub.Api.Models.Dtos;

namespace SupportHub.Tests.Integration;

public class GraphQLTests : IClassFixture<CustomWebApplicationFactory>
{
    private readonly HttpClient _client;

    public GraphQLTests(CustomWebApplicationFactory factory)
    {
        _client = factory.CreateClient();
    }

    private static async Task<HttpResponseMessage> PostGraphQLAsync(HttpClient client, string query) =>
        await client.PostAsJsonAsync("/graphql", new { query });

    [Fact]
    public async Task QueryingTickets_ReturnsExactlyTheFieldsRequested()
    {
        var slug = $"acme-{Guid.NewGuid():N}";
        var client = await TestAuthHelper.CreateTenantWithAuthenticatedClientAsync(_client, "Acme Corp", slug);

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

        var clientA = await TestAuthHelper.CreateTenantWithAuthenticatedClientAsync(_client, "Acme Corp", slugA);
        var customerA = (await (await clientA.PostAsJsonAsync("/api/customers", new CreateCustomerRequest("Priya Sharma", "priya@acme.test")))
            .Content.ReadFromJsonAsync<CustomerResponse>())!;
        await clientA.PostAsJsonAsync("/api/tickets", new CreateTicketRequest(customerA.Id, "Acme-only ticket", "desc", TicketPriority.Low));

        var clientB = await TestAuthHelper.CreateTenantWithAuthenticatedClientAsync(_client, "Globex Corp", slugB);
        var response = await PostGraphQLAsync(clientB, "{ tickets { subject } }");
        var body = await response.Content.ReadAsStringAsync();

        body.Should().NotContain("Acme-only");
    }

    [Fact]
    public async Task QueryingWithNoAuthentication_IsBlockedBeforeGraphQLEvenRuns()
    {
        // GraphQL is mapped with .RequireAuthorization() (see Program.cs) - an unauthenticated
        // caller is rejected by ASP.NET Core's own authorization middleware before the request
        // ever reaches HotChocolate's execution pipeline, same as any other [Authorize]-protected
        // endpoint. There is no tenant header fallback for this endpoint at all anymore - see
        // TenantResolutionMiddleware's own doc comment for why a client-suppliable header is
        // never trusted for a protected endpoint's tenant identity.
        var response = await PostGraphQLAsync(_client, "{ tickets { subject } }");

        response.StatusCode.Should().Be(System.Net.HttpStatusCode.Unauthorized);
    }
}
