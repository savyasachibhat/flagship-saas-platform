using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using SupportHub.Api.Infrastructure.Persistence;

namespace SupportHub.Api.Controllers;

public record NotificationResponse(Guid Id, string Channel, string Recipient, string Subject, string Body, bool Sent, DateTime CreatedAtUtc);

/// <summary>
/// Read-only - nothing in this project ever creates a NotificationRecord through this
/// controller; they're only ever written by INotificationSender, reacting to domain events.
/// This endpoint exists so "did this tenant's customers actually get notified?" has a real,
/// checkable answer via the API, not just a row only visible by querying the database directly.
/// </summary>
[ApiController]
[Route("api/notifications")]
[Authorize]
public class NotificationsController(SupportHubDbContext db) : ControllerBase
{
    [HttpGet]
    public async Task<ActionResult<IReadOnlyList<NotificationResponse>>> GetAll(CancellationToken cancellationToken)
    {
        var notifications = await db.Notifications
            .OrderByDescending(n => n.CreatedAtUtc)
            .Select(n => new NotificationResponse(n.Id, n.Channel.ToString(), n.Recipient, n.Subject, n.Body, n.Sent, n.CreatedAtUtc))
            .ToListAsync(cancellationToken);

        return Ok(notifications);
    }
}
