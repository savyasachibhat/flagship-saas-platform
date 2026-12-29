using System.Net.Http.Json;
using FluentAssertions;
using SupportHub.Api.Controllers;
using SupportHub.Api.Domain.ValueObjects;
using SupportHub.Api.Middleware;
using SupportHub.Api.Models.Dtos;

namespace SupportHub.Tests.Integration;

/// <summary>
/// The real point of these tests: closing a ticket through the real HTTP API dispatches a real
/// domain event, handled by a real domain event handler, which calls a real notification
/// sender that creates its own DI scope and a genuinely separate DbContext instance to write
/// its own row - all from inside the *original* DbContext's own SavedChangesAsync callback.
/// A throwaway console repro proved that doing this naively (reusing the same DbContext
/// instance instead of a fresh scope) causes infinite recursion and a real
/// StackOverflowException - this test is what proves the actual fix doesn't just avoid *that*
/// specific crash but genuinely produces a working, queryable notification.
/// </summary>
public class NotificationTests : IClassFixture<CustomWebApplicationFactory>
{
    private readonly HttpClient _client;

    public NotificationTests(CustomWebApplicationFactory factory)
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
    public async Task ClosingATicket_SendsARealNotificationToTheCustomer()
    {
        var slug = $"acme-{Guid.NewGuid():N}";
        await _client.PostAsJsonAsync("/api/tenants", new CreateTenantRequest("Acme Corp", slug));
        var client = ClientFor(slug);

        var customer = (await (await client.PostAsJsonAsync("/api/customers", new CreateCustomerRequest("Priya Sharma", "priya@acme.test")))
            .Content.ReadFromJsonAsync<CustomerResponse>())!;
        var ticket = (await (await client.PostAsJsonAsync("/api/tickets",
                new CreateTicketRequest(customer.Id, "Subject", "desc", TicketPriority.Low)))
            .Content.ReadFromJsonAsync<TicketResponse>())!;

        await client.PostAsync($"/api/tickets/{ticket.Id}/close", null);

        var notifications = await client.GetFromJsonAsync<List<NotificationResponse>>("/api/notifications");

        notifications.Should().ContainSingle(n =>
            n.Channel == "Email" && n.Recipient == "priya@acme.test" && n.Subject.Contains("closed") && n.Sent);
    }

    [Fact]
    public async Task TenantB_CannotSeeTenantAsNotifications()
    {
        var slugA = $"acme-{Guid.NewGuid():N}";
        var slugB = $"globex-{Guid.NewGuid():N}";
        await _client.PostAsJsonAsync("/api/tenants", new CreateTenantRequest("Acme Corp", slugA));
        await _client.PostAsJsonAsync("/api/tenants", new CreateTenantRequest("Globex Corp", slugB));

        var clientA = ClientFor(slugA);
        var customerA = (await (await clientA.PostAsJsonAsync("/api/customers", new CreateCustomerRequest("Priya Sharma", "priya@acme.test")))
            .Content.ReadFromJsonAsync<CustomerResponse>())!;
        var ticketA = (await (await clientA.PostAsJsonAsync("/api/tickets",
                new CreateTicketRequest(customerA.Id, "Subject", "desc", TicketPriority.Low)))
            .Content.ReadFromJsonAsync<TicketResponse>())!;
        await clientA.PostAsync($"/api/tickets/{ticketA.Id}/close", null);

        var clientB = ClientFor(slugB);
        var notificationsVisibleToB = await clientB.GetFromJsonAsync<List<NotificationResponse>>("/api/notifications");

        notificationsVisibleToB.Should().NotContain(n => n.Recipient == "priya@acme.test");
    }
}
