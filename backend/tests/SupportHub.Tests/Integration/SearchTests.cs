using System.Net.Http.Json;
using FluentAssertions;
using SupportHub.Api.Domain.ValueObjects;
using SupportHub.Api.Middleware;
using SupportHub.Api.Models.Dtos;

namespace SupportHub.Tests.Integration;

/// <summary>
/// Only SqlLikeTicketSearchIndex is exercised here - the Elasticsearch implementation needs a
/// real Elasticsearch instance (no Docker available in this environment, see the main README).
/// This is the path actually used by default (no Elasticsearch:Uri configured), so it's also the
/// one actually worth testing for real rather than leaving entirely unverified.
/// </summary>
public class SearchTests : IClassFixture<CustomWebApplicationFactory>
{
    private readonly HttpClient _client;

    public SearchTests(CustomWebApplicationFactory factory)
    {
        _client = factory.CreateClient();
    }

    private HttpClient ClientFor(string tenantSlug)
    {
        _client.DefaultRequestHeaders.Remove(TenantResolutionMiddleware.TenantSlugHeaderName);
        _client.DefaultRequestHeaders.Add(TenantResolutionMiddleware.TenantSlugHeaderName, tenantSlug);
        return _client;
    }

    [Fact]
    public async Task SearchingBySubjectSubstring_FindsTheMatchingTicket_NotUnrelatedOnes()
    {
        var slug = $"acme-{Guid.NewGuid():N}";
        await _client.PostAsJsonAsync("/api/tenants", new CreateTenantRequest("Acme Corp", slug));
        var client = ClientFor(slug);

        var customer = (await (await client.PostAsJsonAsync("/api/customers", new CreateCustomerRequest("Priya Sharma", "priya@acme.test")))
            .Content.ReadFromJsonAsync<CustomerResponse>())!;

        await client.PostAsJsonAsync("/api/tickets", new CreateTicketRequest(customer.Id, "Printer won't turn on", "desc", TicketPriority.Low));
        await client.PostAsJsonAsync("/api/tickets", new CreateTicketRequest(customer.Id, "VPN keeps disconnecting", "desc", TicketPriority.Low));

        var results = await client.GetFromJsonAsync<List<TicketResponse>>("/api/tickets/search?q=printer");

        results.Should().ContainSingle(t => t.Subject.Contains("Printer"));
        results.Should().NotContain(t => t.Subject.Contains("VPN"));
    }

    [Fact]
    public async Task SearchingInOneTenant_NeverReturnsAnotherTenantsTickets()
    {
        var slugA = $"acme-{Guid.NewGuid():N}";
        var slugB = $"globex-{Guid.NewGuid():N}";
        await _client.PostAsJsonAsync("/api/tenants", new CreateTenantRequest("Acme Corp", slugA));
        await _client.PostAsJsonAsync("/api/tenants", new CreateTenantRequest("Globex Corp", slugB));

        var clientA = ClientFor(slugA);
        var customerA = (await (await clientA.PostAsJsonAsync("/api/customers", new CreateCustomerRequest("Priya Sharma", "priya@acme.test")))
            .Content.ReadFromJsonAsync<CustomerResponse>())!;
        await clientA.PostAsJsonAsync("/api/tickets", new CreateTicketRequest(customerA.Id, "Shared keyword: printer", "desc", TicketPriority.Low));

        var clientB = ClientFor(slugB);
        var customerB = (await (await clientB.PostAsJsonAsync("/api/customers", new CreateCustomerRequest("Rohan Verma", "rohan@globex.test")))
            .Content.ReadFromJsonAsync<CustomerResponse>())!;
        await clientB.PostAsJsonAsync("/api/tickets", new CreateTicketRequest(customerB.Id, "Shared keyword: printer too", "desc", TicketPriority.Low));

        var resultsForB = await clientB.GetFromJsonAsync<List<TicketResponse>>("/api/tickets/search?q=printer");

        resultsForB.Should().ContainSingle();
        resultsForB!.Single().Subject.Should().Contain("too");
    }
}
