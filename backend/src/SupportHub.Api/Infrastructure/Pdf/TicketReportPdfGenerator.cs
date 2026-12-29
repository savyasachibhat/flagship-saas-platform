using QuestPDF.Fluent;
using QuestPDF.Helpers;
using QuestPDF.Infrastructure;
using SupportHub.Api.Domain.Entities;

namespace SupportHub.Api.Infrastructure.Pdf;

/// <summary>
/// QuestPDF's "Community" license (set once, in Program.cs) is free for individuals/
/// organizations with under $1M annual revenue, which covers a personal portfolio project -
/// QuestPDF relicensed away from plain MIT in 2026, checked directly before depending on it
/// rather than assumed from an older, outdated recollection of the library.
/// </summary>
public static class TicketReportPdfGenerator
{
    public static byte[] GenerateTicketSummary(Ticket ticket, string tenantName)
    {
        var document = Document.Create(container =>
        {
            container.Page(page =>
            {
                page.Size(PageSizes.A4);
                page.Margin(2, Unit.Centimetre);
                page.DefaultTextStyle(x => x.FontSize(11));

                page.Header().Column(column =>
                {
                    column.Item().Text(tenantName).FontSize(14).SemiBold();
                    column.Item().Text("Ticket Summary Report").FontSize(20).Bold();
                    column.Item().PaddingTop(5).LineHorizontal(1);
                });

                page.Content().PaddingVertical(10).Column(column =>
                {
                    column.Spacing(8);

                    column.Item().Text($"Ticket: {ticket.Subject}").Bold();
                    column.Item().Text(ticket.Description);

                    column.Item().PaddingTop(5).Row(row =>
                    {
                        row.RelativeItem().Text($"Status: {ticket.Status}");
                        row.RelativeItem().Text($"Priority: {ticket.Priority}");
                    });

                    column.Item().Text($"Created: {ticket.CreatedAtUtc:yyyy-MM-dd HH:mm} UTC");
                    if (ticket.ClosedAtUtc is { } closedAt)
                    {
                        column.Item().Text($"Closed: {closedAt:yyyy-MM-dd HH:mm} UTC");
                    }

                    column.Item().PaddingTop(10).Text("Comments").Bold().FontSize(13);
                    if (ticket.Comments.Count == 0)
                    {
                        column.Item().Text("No comments.").Italic();
                    }

                    foreach (var comment in ticket.Comments.OrderBy(c => c.CreatedAtUtc))
                    {
                        column.Item().BorderLeft(2).PaddingLeft(10).Column(c =>
                        {
                            c.Item().Text($"{comment.Author} — {comment.CreatedAtUtc:yyyy-MM-dd HH:mm} UTC").SemiBold().FontSize(9);
                            c.Item().Text(comment.Body);
                        });
                    }
                });

                page.Footer().AlignCenter().Text(x =>
                {
                    x.Span("Generated ");
                    x.Span(DateTime.UtcNow.ToString("yyyy-MM-dd HH:mm") + " UTC");
                    x.Span(" — Page ");
                    x.CurrentPageNumber();
                    x.Span(" of ");
                    x.TotalPages();
                });
            });
        });

        return document.GeneratePdf();
    }
}
