using SupportHub.Api.Application.Abstractions;
using SupportHub.Api.Domain.Entities;
using SupportHub.Api.Domain.Events;

namespace SupportHub.Api.Application.Notifications;

/// <summary>
/// Unlike TicketClosedNotificationHandler, this one needs no database read at all - every
/// value it needs (TicketId, NewPriority) is already on the event itself, so there's no fresh
/// DbContext scope to create here. An internal "agent" push notification, not a customer-facing
/// one - the recipient is a fixed ops channel name rather than a looked-up customer email,
/// since escalation is something the support team needs to see, not the customer.
/// </summary>
public sealed class TicketEscalatedNotificationHandler(INotificationSender notificationSender)
    : IDomainEventHandler<TicketEscalatedDomainEvent>
{
    public Task HandleAsync(TicketEscalatedDomainEvent domainEvent, CancellationToken cancellationToken) =>
        notificationSender.SendAsync(
            domainEvent.TenantId,
            NotificationChannel.Push,
            "support-team-ops-channel",
            $"Ticket escalated to {domainEvent.NewPriority}",
            $"Ticket {domainEvent.TicketId} has been sitting Open past its response-time budget and was auto-escalated to {domainEvent.NewPriority}.",
            cancellationToken);
}
