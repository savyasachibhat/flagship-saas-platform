using System.Net.Http.Json;
using FluentAssertions;
using Microsoft.Extensions.DependencyInjection;
using SupportHub.Api.Controllers;
using SupportHub.Api.Domain.ValueObjects;
using SupportHub.Api.Infrastructure.BackgroundJobs;
using SupportHub.Api.Models.Dtos;

namespace SupportHub.Tests.Integration;

/// <summary>
/// Calls TenantDigestJob.RunAsync() directly, bypassing Hangfire's own scheduler entirely - same
/// reasoning as 05-report-jobs testing its ReportProcessor/SalesEtlService directly: the job's
/// own logic is what's worth proving, not Hangfire's ability to eventually call a method, and a
/// real Cron.Daily schedule would make this test wait a day.
/// </summary>
public class TenantDigestJobTests : IClassFixture<CustomWebApplicationFactory>
{
    private readonly CustomWebApplicationFactory _factory;
    private readonly HttpClient _client;

    public TenantDigestJobTests(CustomWebApplicationFactory factory)
    {
        _factory = factory;
        _client = factory.CreateClient();
    }

    [Fact]
    public async Task TenantWithRecentTicketActivity_GetsADigestNotification_SentToTheTenantAdmin()
    {
        var slug = $"acme-{Guid.NewGuid():N}";
        var client = await TestAuthHelper.CreateTenantWithAuthenticatedClientAsync(_client, "Acme Corp", slug);

        var customer = (await (await client.PostAsJsonAsync("/api/customers", new CreateCustomerRequest("Priya Sharma", "priya@acme.test")))
            .Content.ReadFromJsonAsync<CustomerResponse>())!;
        var ticket = (await (await client.PostAsJsonAsync("/api/tickets",
                new CreateTicketRequest(customer.Id, "Printer broken", "desc", TicketPriority.Low)))
            .Content.ReadFromJsonAsync<TicketResponse>())!;
        await client.PostAsync($"/api/tickets/{ticket.Id}/close", null);

        using var scope = _factory.Services.CreateScope();
        var job = scope.ServiceProvider.GetRequiredService<TenantDigestJob>();
        await job.RunAsync(CancellationToken.None);

        var notifications = await client.GetFromJsonAsync<List<NotificationResponse>>("/api/notifications");
        notifications.Should().ContainSingle(n => n.Subject.Contains("digest") && n.Body.Contains("1 ticket(s) opened") && n.Body.Contains("1 ticket(s) closed"));
    }

    [Fact]
    public async Task TenantWithNoTicketActivity_GetsNoDigestNotification()
    {
        var slug = $"acme-{Guid.NewGuid():N}";
        var client = await TestAuthHelper.CreateTenantWithAuthenticatedClientAsync(_client, "Acme Corp", slug);

        using var scope = _factory.Services.CreateScope();
        var job = scope.ServiceProvider.GetRequiredService<TenantDigestJob>();
        await job.RunAsync(CancellationToken.None);

        var notifications = await client.GetFromJsonAsync<List<NotificationResponse>>("/api/notifications");
        notifications.Should().NotContain(n => n.Subject.Contains("digest"));
    }
}
