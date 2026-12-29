using System.Net;
using System.Net.Http.Json;
using ClosedXML.Excel;
using FluentAssertions;
using SupportHub.Api.Domain.ValueObjects;
using SupportHub.Api.Middleware;
using SupportHub.Api.Models.Dtos;

namespace SupportHub.Tests.Integration;

public class ImportExportTests : IClassFixture<CustomWebApplicationFactory>
{
    private readonly HttpClient _client;

    public ImportExportTests(CustomWebApplicationFactory factory)
    {
        _client = factory.CreateClient();
    }

    private HttpClient ClientFor(string tenantSlug)
    {
        _client.DefaultRequestHeaders.Remove(TenantResolutionMiddleware.TenantSlugHeaderName);
        _client.DefaultRequestHeaders.Add(TenantResolutionMiddleware.TenantSlugHeaderName, tenantSlug);
        return _client;
    }

    private static byte[] BuildWorkbook(params (string Name, string Email)[] rows)
    {
        using var workbook = new XLWorkbook();
        var ws = workbook.Worksheets.Add("Customers");
        ws.Cell(1, 1).Value = "Name";
        ws.Cell(1, 2).Value = "Email";

        var row = 2;
        foreach (var (name, email) in rows)
        {
            ws.Cell(row, 1).Value = name;
            ws.Cell(row, 2).Value = email;
            row++;
        }

        using var ms = new MemoryStream();
        workbook.SaveAs(ms);
        return ms.ToArray();
    }

    [Fact]
    public async Task ImportingAValidExcelFile_CreatesAllCustomers()
    {
        var slug = $"acme-{Guid.NewGuid():N}";
        await _client.PostAsJsonAsync("/api/tenants", new CreateTenantRequest("Acme Corp", slug));
        var client = ClientFor(slug);

        var workbookBytes = BuildWorkbook(("Priya Sharma", "priya@acme.test"), ("Rohan Verma", "rohan@acme.test"));
        using var content = new MultipartFormDataContent();
        content.Add(new ByteArrayContent(workbookBytes), "file", "customers.xlsx");

        var response = await client.PostAsync("/api/customers/import", content);

        response.StatusCode.Should().Be(HttpStatusCode.OK);
        var summary = (await response.Content.ReadFromJsonAsync<CustomerImportSummaryResponse>())!;
        summary.ImportedCount.Should().Be(2);
        summary.FailedCount.Should().Be(0);

        var customers = await client.GetFromJsonAsync<List<CustomerResponse>>("/api/customers");
        customers.Should().Contain(c => c.Email == "priya@acme.test").And.Contain(c => c.Email == "rohan@acme.test");
    }

    [Fact]
    public async Task ImportingAFileWithOneBadRow_ImportsTheGoodRowsAndReportsTheBadOne()
    {
        var slug = $"acme-{Guid.NewGuid():N}";
        await _client.PostAsJsonAsync("/api/tenants", new CreateTenantRequest("Acme Corp", slug));
        var client = ClientFor(slug);

        // Row 2 is valid, row 3 has an invalid email - this is the actual behavior worth
        // proving: one bad row doesn't sink the whole import, and the caller finds out exactly
        // which row and why.
        var workbookBytes = BuildWorkbook(("Priya Sharma", "priya@acme.test"), ("Bad Row", "not-an-email"));
        using var content = new MultipartFormDataContent();
        content.Add(new ByteArrayContent(workbookBytes), "file", "customers.xlsx");

        var response = await client.PostAsync("/api/customers/import", content);

        var summary = (await response.Content.ReadFromJsonAsync<CustomerImportSummaryResponse>())!;
        summary.ImportedCount.Should().Be(1);
        summary.FailedCount.Should().Be(1);
        summary.Errors.Should().ContainSingle(e => e.RowNumber == 3);
    }

    [Fact]
    public async Task ExportingTickets_ReturnsRealCsvWithTheTicketsSubjectInIt()
    {
        var slug = $"acme-{Guid.NewGuid():N}";
        await _client.PostAsJsonAsync("/api/tenants", new CreateTenantRequest("Acme Corp", slug));
        var client = ClientFor(slug);

        var customer = (await (await client.PostAsJsonAsync("/api/customers", new CreateCustomerRequest("Priya Sharma", "priya@acme.test")))
            .Content.ReadFromJsonAsync<CustomerResponse>())!;
        await client.PostAsJsonAsync("/api/tickets", new CreateTicketRequest(customer.Id, "Printer, broken \"again\"", "desc", TicketPriority.Low));

        var response = await client.GetAsync("/api/tickets/export");

        response.StatusCode.Should().Be(HttpStatusCode.OK);
        response.Content.Headers.ContentType!.MediaType.Should().Be("text/csv");
        var csv = await response.Content.ReadAsStringAsync();
        csv.Should().Contain("Id,Subject,Status,Priority");
        // The subject itself contains a comma and a quote - this is the real proof the exporter's
        // quoting logic works, not just that *some* CSV came back.
        csv.Should().Contain("\"Printer, broken \"\"again\"\"\"");
    }
}
