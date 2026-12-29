using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using SupportHub.Api.Application.Abstractions;
using SupportHub.Api.Authorization;
using SupportHub.Api.Domain.Entities;
using SupportHub.Api.Domain.ValueObjects;
using SupportHub.Api.Infrastructure.Observability;
using SupportHub.Api.Infrastructure.Persistence;
using SupportHub.Api.Infrastructure.Storage;
using SupportHub.Api.Models.Dtos;

namespace SupportHub.Api.Controllers;

[ApiController]
[Route("api/tickets")]
[Authorize]
public class TicketsController(
    SupportHubDbContext db, ICurrentTenantService currentTenant, IAttachmentStorage attachmentStorage, ITicketSearchIndex searchIndex,
    SupportHubMetrics metrics)
    : ControllerBase
{
    private static TicketResponse ToResponse(Ticket t) => new(
        t.Id.Value, t.CustomerId.Value, t.Subject, t.Description, t.Status.ToString(), t.Priority.ToString(),
        t.CreatedAtUtc, t.LastActivityAtUtc, t.ClosedAtUtc,
        t.Comments.Select(c => new TicketCommentResponse(c.Author, c.Body, c.CreatedAtUtc)).ToList(),
        t.Attachments.Select(a => new TicketAttachmentResponse(a.Id, a.FileName, a.ContentType, a.SizeInBytes, a.UploadedAtUtc)).ToList());

    [HttpGet]
    public async Task<ActionResult<IReadOnlyList<TicketResponse>>> GetAll(CancellationToken cancellationToken)
    {
        // AsSplitQuery() everywhere a Ticket is loaded with both Comments and Attachments -
        // without it, EF Core's own startup-time warning (confirmed live, not just read in docs)
        // is correct: a single SQL query joining two separate one-to-many collections produces a
        // cartesian product (every comment row paired with every attachment row). A ticket with
        // 10 comments and 5 attachments would come back as 50 joined rows to de-duplicate, not
        // 15 - it still works today only because the test/demo data is too small to notice the
        // quadratic blowup. AsSplitQuery() runs one simple query per collection instead - more
        // round trips, but no cartesian risk, and the one EF Core itself recommends here.
        var tickets = await db.Tickets
            .Include(t => t.Comments)
            .Include(t => t.Attachments)
            .AsSplitQuery()
            .OrderByDescending(t => t.LastActivityAtUtc)
            .ToListAsync(cancellationToken);

        return Ok(tickets.Select(ToResponse).ToList());
    }

    [HttpGet("{id:guid}")]
    public async Task<ActionResult<TicketResponse>> GetById(Guid id, CancellationToken cancellationToken)
    {
        var ticket = await db.Tickets.Include(t => t.Comments).Include(t => t.Attachments).AsSplitQuery()
            .FirstOrDefaultAsync(t => t.Id == new TicketId(id), cancellationToken);
        return ticket is null ? NotFound() : Ok(ToResponse(ticket));
    }

    [HttpPost]
    public async Task<ActionResult<TicketResponse>> Create([FromBody] CreateTicketRequest request, CancellationToken cancellationToken)
    {
        if (currentTenant.TenantId is not { } tenantId)
        {
            return Problem(title: "No tenant resolved", statusCode: StatusCodes.Status400BadRequest);
        }

        var customerId = new CustomerId(request.CustomerId);
        var customerExists = await db.Customers.AnyAsync(c => c.Id == customerId, cancellationToken);
        if (!customerExists)
        {
            return Problem(title: "Unknown customer", detail: $"Customer {request.CustomerId} does not exist for this tenant.", statusCode: StatusCodes.Status400BadRequest);
        }

        Ticket ticket;
        try
        {
            ticket = Ticket.Open(tenantId, customerId, request.Subject, request.Description, request.Priority);
        }
        catch (ArgumentException ex)
        {
            return Problem(title: "Invalid ticket", detail: ex.Message, statusCode: StatusCodes.Status400BadRequest);
        }

        db.Tickets.Add(ticket);
        await db.SaveChangesAsync(cancellationToken);
        await searchIndex.IndexAsync(ticket, cancellationToken);
        metrics.RecordTicketCreated();

        return CreatedAtAction(nameof(GetById), new { id = ticket.Id.Value }, ToResponse(ticket));
    }

    [HttpGet("search")]
    public async Task<ActionResult<IReadOnlyList<TicketResponse>>> Search([FromQuery] string q, CancellationToken cancellationToken)
    {
        if (currentTenant.TenantId is not { } tenantId)
        {
            return Problem(title: "No tenant resolved", statusCode: StatusCodes.Status400BadRequest);
        }

        var matchingIds = await searchIndex.SearchAsync(tenantId, q, cancellationToken);
        var matchingIdSet = matchingIds.ToHashSet();

        var tickets = await db.Tickets.Include(t => t.Comments).Include(t => t.Attachments).AsSplitQuery()
            .Where(t => matchingIdSet.Contains(t.Id))
            .ToListAsync(cancellationToken);

        return Ok(tickets.Select(ToResponse).ToList());
    }

    [HttpPost("{id:guid}/comments")]
    public async Task<ActionResult<TicketResponse>> AddComment(Guid id, [FromBody] AddCommentRequest request, CancellationToken cancellationToken)
    {
        var ticket = await db.Tickets.Include(t => t.Comments).Include(t => t.Attachments).AsSplitQuery().FirstOrDefaultAsync(t => t.Id == new TicketId(id), cancellationToken);
        if (ticket is null)
        {
            return NotFound();
        }

        try
        {
            ticket.AddComment(request.Author, request.Body);
        }
        catch (InvalidOperationException ex)
        {
            return Problem(title: "Cannot add comment", detail: ex.Message, statusCode: StatusCodes.Status409Conflict);
        }

        await db.SaveChangesAsync(cancellationToken);
        return Ok(ToResponse(ticket));
    }

    [HttpPost("{id:guid}/resolve")]
    public Task<ActionResult<TicketResponse>> Resolve(Guid id, CancellationToken cancellationToken) =>
        ApplyTransition(id, ticket => ticket.Resolve(), cancellationToken);

    [HttpPost("{id:guid}/close")]
    public Task<ActionResult<TicketResponse>> Close(Guid id, CancellationToken cancellationToken) =>
        ApplyTransition(id, ticket => { ticket.Close(); metrics.RecordTicketClosed(); }, cancellationToken);

    [HttpPost("{id:guid}/reopen")]
    public Task<ActionResult<TicketResponse>> Reopen(Guid id, CancellationToken cancellationToken) =>
        ApplyTransition(id, ticket => ticket.Reopen(), cancellationToken);

    private async Task<ActionResult<TicketResponse>> ApplyTransition(Guid id, Action<Ticket> transition, CancellationToken cancellationToken)
    {
        var ticket = await db.Tickets.Include(t => t.Comments).Include(t => t.Attachments).AsSplitQuery().FirstOrDefaultAsync(t => t.Id == new TicketId(id), cancellationToken);
        if (ticket is null)
        {
            return NotFound();
        }

        try
        {
            transition(ticket);
        }
        catch (InvalidOperationException ex)
        {
            return Problem(title: "Invalid status transition", detail: ex.Message, statusCode: StatusCodes.Status409Conflict);
        }

        await db.SaveChangesAsync(cancellationToken);
        return Ok(ToResponse(ticket));
    }

    [HttpDelete("{id:guid}")]
    [Authorize(Policy = Policies.CanDeleteTickets)]
    public async Task<IActionResult> Delete(Guid id, CancellationToken cancellationToken)
    {
        var ticket = await db.Tickets.FirstOrDefaultAsync(t => t.Id == new TicketId(id), cancellationToken);
        if (ticket is null)
        {
            return NotFound();
        }

        db.Tickets.Remove(ticket);
        await db.SaveChangesAsync(cancellationToken);
        return NoContent();
    }

    [HttpPost("{id:guid}/attachments")]
    [RequestSizeLimit(20 * 1024 * 1024)] // 20MB - a real limit, not unbounded, for a portfolio demo endpoint
    public async Task<ActionResult<TicketResponse>> UploadAttachment(Guid id, IFormFile file, CancellationToken cancellationToken)
    {
        if (currentTenant.TenantId is not { } tenantId)
        {
            return Problem(title: "No tenant resolved", statusCode: StatusCodes.Status400BadRequest);
        }

        var ticket = await db.Tickets.Include(t => t.Comments).Include(t => t.Attachments).AsSplitQuery()
            .FirstOrDefaultAsync(t => t.Id == new TicketId(id), cancellationToken);
        if (ticket is null)
        {
            return NotFound();
        }

        if (file.Length == 0)
        {
            return Problem(title: "Empty file", statusCode: StatusCodes.Status400BadRequest);
        }

        await using var stream = file.OpenReadStream();
        var storageKey = await attachmentStorage.SaveAsync(tenantId.Value, id, file.FileName, stream, cancellationToken);
        ticket.AddAttachment(file.FileName, file.ContentType, file.Length, storageKey);

        await db.SaveChangesAsync(cancellationToken);
        return Ok(ToResponse(ticket));
    }

    [HttpGet("{id:guid}/attachments/{attachmentId:guid}")]
    public async Task<IActionResult> DownloadAttachment(Guid id, Guid attachmentId, CancellationToken cancellationToken)
    {
        var ticket = await db.Tickets.Include(t => t.Attachments)
            .FirstOrDefaultAsync(t => t.Id == new TicketId(id), cancellationToken);
        var attachment = ticket?.Attachments.FirstOrDefault(a => a.Id == attachmentId);
        if (attachment is null)
        {
            return NotFound();
        }

        var stream = await attachmentStorage.OpenReadAsync(attachment.StorageKey, cancellationToken);
        return File(stream, attachment.ContentType, attachment.FileName);
    }

    [HttpGet("export")]
    public async Task<IActionResult> Export(CancellationToken cancellationToken)
    {
        var tickets = await db.Tickets.Include(t => t.Comments).ToListAsync(cancellationToken);
        var csv = Infrastructure.ImportExport.TicketCsvExporter.Export(tickets);
        return File(System.Text.Encoding.UTF8.GetBytes(csv), "text/csv", $"tickets-{DateTime.UtcNow:yyyy-MM-dd}.csv");
    }

    [HttpGet("{id:guid}/report.pdf")]
    public async Task<IActionResult> DownloadReport(Guid id, CancellationToken cancellationToken)
    {
        if (currentTenant.TenantId is not { } tenantId)
        {
            return Problem(title: "No tenant resolved", statusCode: StatusCodes.Status400BadRequest);
        }

        var ticket = await db.Tickets.Include(t => t.Comments)
            .FirstOrDefaultAsync(t => t.Id == new TicketId(id), cancellationToken);
        if (ticket is null)
        {
            return NotFound();
        }

        // IgnoreQueryFilters() isn't needed here - Tenant doesn't implement ITenantScoped, same
        // as TenantResolutionMiddleware's own lookup.
        var tenant = await db.Tenants.FirstAsync(t => t.Id == tenantId, cancellationToken);
        var pdfBytes = Infrastructure.Pdf.TicketReportPdfGenerator.GenerateTicketSummary(ticket, tenant.Name);

        return File(pdfBytes, "application/pdf", $"ticket-{ticket.Id.Value}-report.pdf");
    }
}
