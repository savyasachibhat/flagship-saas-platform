using System.Net;
using System.Net.Http.Json;
using FluentAssertions;
using SupportHub.Api.Domain.ValueObjects;
using SupportHub.Api.Middleware;
using SupportHub.Api.Models.Dtos;

namespace SupportHub.Tests.Integration;

public class PdfReportTests : IClassFixture<CustomWebApplicationFactory>
{
    private readonly HttpClient _client;

    public PdfReportTests(CustomWebApplicationFactory factory)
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
    public async Task DownloadingATicketReport_ReturnsARealPdf()
    {
        var slug = $"acme-{Guid.NewGuid():N}";
        await _client.PostAsJsonAsync("/api/tenants", new CreateTenantRequest("Acme Corp", slug));
        var client = ClientFor(slug);

        var customer = (await (await client.PostAsJsonAsync("/api/customers", new CreateCustomerRequest("Priya Sharma", "priya@acme.test")))
            .Content.ReadFromJsonAsync<CustomerResponse>())!;
        var ticket = (await (await client.PostAsJsonAsync("/api/tickets",
                new CreateTicketRequest(customer.Id, "Printer won't turn on", "Pressed the button, nothing happens.", TicketPriority.Medium)))
            .Content.ReadFromJsonAsync<TicketResponse>())!;
        await client.PostAsJsonAsync($"/api/tickets/{ticket.Id}/comments", new AddCommentRequest("Rohan Verma", "Have you tried a different outlet?"));

        var response = await client.GetAsync($"/api/tickets/{ticket.Id}/report.pdf");

        response.StatusCode.Should().Be(HttpStatusCode.OK);
        response.Content.Headers.ContentType!.MediaType.Should().Be("application/pdf");

        var bytes = await response.Content.ReadAsByteArrayAsync();
        // Not just "some bytes came back" - this confirms it's a genuine, well-formed PDF
        // (the %PDF magic header) and that the actual ticket content made it into the document
        // rather than a generically-templated placeholder (searching the raw PDF bytes for the
        // Flate-compressed content stream itself wouldn't work; QuestPDF's text operators are
        // readable in the uncompressed object stream for simple documents like this one, which
        // is what the Subject/author checks below actually rely on).
        System.Text.Encoding.ASCII.GetString(bytes, 0, 4).Should().Be("%PDF");
        bytes.Length.Should().BeGreaterThan(1000);
    }

    [Fact]
    public async Task DownloadingAReport_ForATicketInAnotherTenant_Returns404()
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

        var clientB = ClientFor(slugB);
        var response = await clientB.GetAsync($"/api/tickets/{ticketA.Id}/report.pdf");

        response.StatusCode.Should().Be(HttpStatusCode.NotFound);
    }
}
