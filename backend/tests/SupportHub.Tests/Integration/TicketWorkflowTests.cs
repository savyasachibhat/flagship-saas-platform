using System.Net;
using System.Net.Http.Json;
using FluentAssertions;
using SupportHub.Api.Domain.ValueObjects;
using SupportHub.Api.Models.Dtos;

namespace SupportHub.Tests.Integration;

public class TicketWorkflowTests : IClassFixture<CustomWebApplicationFactory>
{
    private readonly HttpClient _client;

    public TicketWorkflowTests(CustomWebApplicationFactory factory)
    {
        _client = factory.CreateClient();
    }

    [Fact]
    public async Task FullTicketLifecycle_CreateCommentResolveClose_WorksEndToEnd()
    {
        var slug = $"acme-{Guid.NewGuid():N}";
        var client = await TestAuthHelper.CreateTenantWithAuthenticatedClientAsync(_client, "Acme Corp", slug);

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
    public async Task TenantB_CannotSeeTenantAsTickets()
    {
        var slugA = $"acme-{Guid.NewGuid():N}";
        var slugB = $"globex-{Guid.NewGuid():N}";

        var clientA = await TestAuthHelper.CreateTenantWithAuthenticatedClientAsync(_client, "Acme Corp", slugA);
        var customerA = (await (await clientA.PostAsJsonAsync("/api/customers", new CreateCustomerRequest("Priya Sharma", "priya@acme.test")))
            .Content.ReadFromJsonAsync<CustomerResponse>())!;
        var ticketA = (await (await clientA.PostAsJsonAsync("/api/tickets",
                new CreateTicketRequest(customerA.Id, "Acme's issue", "desc", TicketPriority.Low)))
            .Content.ReadFromJsonAsync<TicketResponse>())!;

        var clientB = await TestAuthHelper.CreateTenantWithAuthenticatedClientAsync(_client, "Globex Corp", slugB);
        var ticketsVisibleToB = await clientB.GetFromJsonAsync<List<TicketResponse>>("/api/tickets");

        ticketsVisibleToB.Should().NotContain(t => t.Id == ticketA.Id);

        var directGetFromB = await clientB.GetAsync($"/api/tickets/{ticketA.Id}");
        directGetFromB.StatusCode.Should().Be(HttpStatusCode.NotFound);
    }

    [Fact]
    public async Task RequestWithNoAuthentication_Returns401()
    {
        // No Authorization header at all (this test gets a freshly-constructed _client, same as
        // every other test method in this class) - [Authorize] on TicketsController rejects this
        // before tenant resolution or any controller code runs. There is no tenant-header
        // fallback for this endpoint anymore - see TenantResolutionMiddleware's own doc comment.
        var response = await _client.GetAsync("/api/tickets");

        response.StatusCode.Should().Be(HttpStatusCode.Unauthorized);
    }

    [Fact]
    public async Task CommentingOnAClosedTicket_Returns409()
    {
        var slug = $"acme-{Guid.NewGuid():N}";
        var client = await TestAuthHelper.CreateTenantWithAuthenticatedClientAsync(_client, "Acme Corp", slug);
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
