using SupportHub.Api.Domain.Abstractions;
using SupportHub.Api.Domain.ValueObjects;

namespace SupportHub.Api.Domain.Events;

public sealed record TicketCreatedDomainEvent(TicketId TicketId, TenantId TenantId, CustomerId CustomerId, string Subject)
    : IDomainEvent
{
    public DateTime OccurredAtUtc { get; } = DateTime.UtcNow;
}

public sealed record TicketResolvedDomainEvent(TicketId TicketId, TenantId TenantId, CustomerId CustomerId)
    : IDomainEvent
{
    public DateTime OccurredAtUtc { get; } = DateTime.UtcNow;
}

public sealed record TicketClosedDomainEvent(TicketId TicketId, TenantId TenantId, CustomerId CustomerId)
    : IDomainEvent
{
    public DateTime OccurredAtUtc { get; } = DateTime.UtcNow;
}

public sealed record TicketReopenedDomainEvent(TicketId TicketId, TenantId TenantId, CustomerId CustomerId)
    : IDomainEvent
{
    public DateTime OccurredAtUtc { get; } = DateTime.UtcNow;
}

public sealed record TicketCommentAddedDomainEvent(TicketId TicketId, TenantId TenantId, CustomerId CustomerId, string CommentAuthor)
    : IDomainEvent
{
    public DateTime OccurredAtUtc { get; } = DateTime.UtcNow;
}

/// <summary>
/// Raised when a ticket has been Open (never picked up) past its priority's response-time
/// budget - the actual business rule lives on the Ticket aggregate (see
/// Ticket.EscalateIfOverdue), this event just carries the "something changed, a notification
/// might be warranted" signal to whoever is listening.
/// </summary>
public sealed record TicketEscalatedDomainEvent(TicketId TicketId, TenantId TenantId, TicketPriority NewPriority)
    : IDomainEvent
{
    public DateTime OccurredAtUtc { get; } = DateTime.UtcNow;
}
