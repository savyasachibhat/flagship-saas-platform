using System.Globalization;
using System.Text;
using SupportHub.Api.Domain.Entities;

namespace SupportHub.Api.Infrastructure.ImportExport;

/// <summary>
/// Hand-written, not a library - CSV this simple (a handful of known, mostly-safe columns) is a
/// scope where adding a dependency (CsvHelper etc.) just to call one Write method would be more
/// machinery than the problem needs. QuoteIfNeeded below is the one genuinely easy-to-get-wrong
/// part (a ticket subject containing a comma or a quote character must not silently corrupt the
/// column structure), so that part is isolated and real quoting rules are applied, not skipped.
/// </summary>
public static class TicketCsvExporter
{
    public static string Export(IEnumerable<Ticket> tickets)
    {
        var sb = new StringBuilder();
        sb.AppendLine("Id,Subject,Status,Priority,CreatedAtUtc,LastActivityAtUtc,ClosedAtUtc,CommentCount");

        foreach (var ticket in tickets)
        {
            sb.Append(QuoteIfNeeded(ticket.Id.Value.ToString())).Append(',')
              .Append(QuoteIfNeeded(ticket.Subject)).Append(',')
              .Append(ticket.Status).Append(',')
              .Append(ticket.Priority).Append(',')
              .Append(ticket.CreatedAtUtc.ToString("O", CultureInfo.InvariantCulture)).Append(',')
              .Append(ticket.LastActivityAtUtc.ToString("O", CultureInfo.InvariantCulture)).Append(',')
              .Append(ticket.ClosedAtUtc?.ToString("O", CultureInfo.InvariantCulture)).Append(',')
              .Append(ticket.Comments.Count)
              .AppendLine();
        }

        return sb.ToString();
    }

    private static string QuoteIfNeeded(string value)
    {
        if (!value.Contains(',') && !value.Contains('"') && !value.Contains('\n'))
        {
            return value;
        }

        return $"\"{value.Replace("\"", "\"\"")}\"";
    }
}
