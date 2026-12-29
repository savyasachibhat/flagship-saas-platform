using ClosedXML.Excel;
using SupportHub.Api.Domain.Entities;
using SupportHub.Api.Domain.ValueObjects;

namespace SupportHub.Api.Infrastructure.ImportExport;

public sealed record CustomerImportRowResult(int RowNumber, bool Succeeded, string? Error);

public sealed record CustomerImportResult(IReadOnlyList<Customer> Imported, IReadOnlyList<CustomerImportRowResult> RowResults);

/// <summary>
/// Expects a worksheet with "Name" and "Email" headers in row 1, one customer per row after
/// that - deliberately tolerant of individual bad rows (a malformed email, a blank name) rather
/// than failing the whole import on the first problem; a real admin importing 200 customers
/// from a spreadsheet exported by some other system is far more likely to want "197 imported, 3
/// rows need fixing" than to redo the whole file because row 42 had a typo.
/// </summary>
public static class CustomerExcelImporter
{
    public static CustomerImportResult Import(Stream xlsxStream, TenantId tenantId)
    {
        using var workbook = new XLWorkbook(xlsxStream);
        var worksheet = workbook.Worksheet(1);
        var lastRowUsed = worksheet.LastRowUsed();

        var imported = new List<Customer>();
        var rowResults = new List<CustomerImportRowResult>();

        if (lastRowUsed is null || lastRowUsed.RowNumber() < 2)
        {
            return new CustomerImportResult(imported, rowResults);
        }

        for (var row = 2; row <= lastRowUsed.RowNumber(); row++)
        {
            var name = worksheet.Cell(row, 1).GetString().Trim();
            var emailRaw = worksheet.Cell(row, 2).GetString().Trim();

            if (string.IsNullOrWhiteSpace(name) && string.IsNullOrWhiteSpace(emailRaw))
            {
                continue; // a genuinely blank row (trailing spreadsheet rows), not a bad row
            }

            try
            {
                var email = new EmailAddress(emailRaw);
                var customer = Customer.Create(tenantId, name, email);
                imported.Add(customer);
                rowResults.Add(new CustomerImportRowResult(row, true, null));
            }
            catch (ArgumentException ex)
            {
                rowResults.Add(new CustomerImportRowResult(row, false, ex.Message));
            }
        }

        return new CustomerImportResult(imported, rowResults);
    }
}
