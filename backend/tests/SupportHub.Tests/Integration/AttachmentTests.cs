using System.Net;
using System.Net.Http.Json;
using System.Text;
using FluentAssertions;
using SupportHub.Api.Domain.ValueObjects;
using SupportHub.Api.Middleware;
using SupportHub.Api.Models.Dtos;

namespace SupportHub.Tests.Integration;

public class AttachmentTests : IClassFixture<CustomWebApplicationFactory>
{
    private readonly HttpClient _client;

    public AttachmentTests(CustomWebApplicationFactory factory)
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
    public async Task UploadingAFile_ThenDownloadingIt_RoundTripsTheExactSameBytes()
    {
        var slug = $"acme-{Guid.NewGuid():N}";
        await _client.PostAsJsonAsync("/api/tenants", new CreateTenantRequest("Acme Corp", slug));
        var client = ClientFor(slug);

        var customer = (await (await client.PostAsJsonAsync("/api/customers", new CreateCustomerRequest("Priya Sharma", "priya@acme.test")))
            .Content.ReadFromJsonAsync<CustomerResponse>())!;
        var ticket = (await (await client.PostAsJsonAsync("/api/tickets",
                new CreateTicketRequest(customer.Id, "Subject", "desc", TicketPriority.Low)))
            .Content.ReadFromJsonAsync<TicketResponse>())!;

        var fileBytes = Encoding.UTF8.GetBytes("This is a screenshot of the broken printer's error light. (not a real image, just test bytes)");
        using var content = new MultipartFormDataContent();
        using var fileContent = new ByteArrayContent(fileBytes);
        fileContent.Headers.ContentType = new System.Net.Http.Headers.MediaTypeHeaderValue("text/plain");
        content.Add(fileContent, "file", "error-screenshot.txt");

        var uploadResponse = await client.PostAsync($"/api/tickets/{ticket.Id}/attachments", content);
        uploadResponse.StatusCode.Should().Be(HttpStatusCode.OK);
        var afterUpload = (await uploadResponse.Content.ReadFromJsonAsync<TicketResponse>())!;
        afterUpload.Attachments.Should().ContainSingle(a => a.FileName == "error-screenshot.txt" && a.SizeInBytes == fileBytes.Length);

        var attachmentId = afterUpload.Attachments.Single().Id;
        var downloadResponse = await client.GetAsync($"/api/tickets/{ticket.Id}/attachments/{attachmentId}");
        downloadResponse.StatusCode.Should().Be(HttpStatusCode.OK);
        var downloadedBytes = await downloadResponse.Content.ReadAsByteArrayAsync();

        downloadedBytes.Should().BeEquivalentTo(fileBytes);
    }

    [Fact]
    public async Task DownloadingAnAttachment_FromAnotherTenant_Returns404()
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

        using var content = new MultipartFormDataContent();
        using var fileContent = new ByteArrayContent("secret acme data"u8.ToArray());
        content.Add(fileContent, "file", "secret.txt");
        var uploadResponse = await clientA.PostAsync($"/api/tickets/{ticketA.Id}/attachments", content);
        var afterUpload = (await uploadResponse.Content.ReadFromJsonAsync<TicketResponse>())!;
        var attachmentId = afterUpload.Attachments.Single().Id;

        var clientB = ClientFor(slugB);
        // Tenant B doesn't even know ticketA.Id exists (its own /api/tickets list never
        // included it - see TicketWorkflowTests), but this proves the download endpoint itself
        // also refuses a direct, guessed-URL request, not just that the list happens to omit it.
        var downloadResponse = await clientB.GetAsync($"/api/tickets/{ticketA.Id}/attachments/{attachmentId}");

        downloadResponse.StatusCode.Should().Be(HttpStatusCode.NotFound);
    }
}
