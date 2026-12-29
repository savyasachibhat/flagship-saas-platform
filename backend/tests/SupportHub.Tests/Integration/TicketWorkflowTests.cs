using System.Net;
using System.Net.Http.Json;
using FluentAssertions;
using SupportHub.Api.Domain.ValueObjects;
using SupportHub.Api.Middleware;
using SupportHub.Api.Models.Dtos;

namespace SupportHub.Tests.Integration;

public class TicketWorkflowTests : IClassFixture<CustomWebApplicationFactory>
{
    private readonly HttpClient _client;

    public TicketWorkflowTests(CustomWebApplicationFactory factory)
    {
        _client = factory.CreateClient();
    }

    private async Task<string> CreateTenantAsync(string name, string slug)
    {
        var response = await _client.PostAsJsonAsync("/api/tenants", new CreateTenantRequest(name, slug));
        response.StatusCode.Should().Be(HttpStatusCode.OK);
        return slug;
    }

    private HttpClient ClientFor(string tenantSlug)
    {
        var client = _client;
        client.DefaultRequestHeaders.Remove(TenantResolutionMiddleware.TenantSlugHeaderName);
        client.DefaultRequestHeaders.Add(TenantResolutionMiddleware.TenantSlugHeaderName, tenantSlug);
        return client;
    }

    [Fact]
    public async Task FullTicketLifecycle_CreateCommentResolveClose_WorksEndToEnd()
    {
        var slug = await CreateTenantAsync("Acme Corp", $"acme-{Guid.NewGuid():N}");
        var client = ClientFor(slug);

        var customerResponse = await client.PostAsJsonAsync("/api/customers", new CreateCustomerRequest("Priya Sharma", "priya@acme.test"));
        customerResponse.StatusCode.Should().Be(HttpStatusCode.Created);
        var customer = (await customerResponse.Content.ReadFromJsonAsync<CustomerResponse>())!;

        var ticketResponse = await client.PostAsJsonAsync("/api/tickets",
            new CreateTicketRequest(customer.Id, "Printer won't turn on", "Pressed the button, nothing.", TicketPriority.Medium));
        ticketResponse.StatusCode.Should().Be(HttpStatusCode.Created);
        var ticket = (await ticketResponse.Content.ReadFromJsonAsync<TicketResponse>())!;
        ticket.Status.Should().Be("Open");

        var commentResponse = await client.PostAsJsonAsync($"/api/tickets/{ticket.Id}/comments",
            new AddCommentRequest("Rohan Verma", "Have you tried a different outlet?"));
        commentResponse.StatusCode.Should().Be(HttpStatusCode.OK);
        var afterComment = (await commentResponse.Content.ReadFromJsonAsync<TicketResponse>())!;
        afterComment.Comments.Should().ContainSingle(c => c.Author == "Rohan Verma");

        var resolveResponse = await client.PostAsync($"/api/tickets/{ticket.Id}/resolve", null);
        resolveResponse.StatusCode.Should().Be(HttpStatusCode.OK);
        (await resolveResponse.Content.ReadFromJsonAsync<TicketResponse>())!.Status.Should().Be("Resolved");

        var closeResponse = await client.PostAsync($"/api/tickets/{ticket.Id}/close", null);
        closeResponse.StatusCode.Should().Be(HttpStatusCode.OK);
        var closed = (await closeResponse.Content.ReadFromJsonAsync<TicketResponse>())!;
        closed.Status.Should().Be("Closed");
        closed.ClosedAtUtc.Should().NotBeNull();
    }

    [Fact]
    public async Task TenantB_CannotSeeTenantAsTickets_EvenWithAValidTenantHeader()
    {
        var slugA = await CreateTenantAsync("Acme Corp", $"acme-{Guid.NewGuid():N}");
        var slugB = await CreateTenantAsync("Globex Corp", $"globex-{Guid.NewGuid():N}");

        var clientA = ClientFor(slugA);
        var customerA = (await (await clientA.PostAsJsonAsync("/api/customers", new CreateCustomerRequest("Priya Sharma", "priya@acme.test")))
            .Content.ReadFromJsonAsync<CustomerResponse>())!;
        var ticketA = (await (await clientA.PostAsJsonAsync("/api/tickets",
                new CreateTicketRequest(customerA.Id, "Acme's issue", "desc", TicketPriority.Low)))
            .Content.ReadFromJsonAsync<TicketResponse>())!;

        var clientB = ClientFor(slugB);
        var ticketsVisibleToB = await clientB.GetFromJsonAsync<List<TicketResponse>>("/api/tickets");

        ticketsVisibleToB.Should().NotContain(t => t.Id == ticketA.Id);

        var directGetFromB = await clientB.GetAsync($"/api/tickets/{ticketA.Id}");
        directGetFromB.StatusCode.Should().Be(HttpStatusCode.NotFound);
    }

    [Fact]
    public async Task RequestWithNoTenantHeader_Returns400()
    {
        var client = _client;
        client.DefaultRequestHeaders.Remove(TenantResolutionMiddleware.TenantSlugHeaderName);

        var response = await client.GetAsync("/api/tickets");

        response.StatusCode.Should().Be(HttpStatusCode.BadRequest);
    }

    [Fact]
    public async Task CommentingOnAClosedTicket_Returns409()
    {
        var slug = await CreateTenantAsync("Acme Corp", $"acme-{Guid.NewGuid():N}");
        var client = ClientFor(slug);
        var customer = (await (await client.PostAsJsonAsync("/api/customers", new CreateCustomerRequest("Priya Sharma", "priya@acme.test")))
            .Content.ReadFromJsonAsync<CustomerResponse>())!;
        var ticket = (await (await client.PostAsJsonAsync("/api/tickets",
                new CreateTicketRequest(customer.Id, "Subject", "desc", TicketPriority.Low)))
            .Content.ReadFromJsonAsync<TicketResponse>())!;
        await client.PostAsync($"/api/tickets/{ticket.Id}/close", null);

        var commentResponse = await client.PostAsJsonAsync($"/api/tickets/{ticket.Id}/comments", new AddCommentRequest("Rohan Verma", "Still broken"));

        commentResponse.StatusCode.Should().Be(HttpStatusCode.Conflict);
    }
}
