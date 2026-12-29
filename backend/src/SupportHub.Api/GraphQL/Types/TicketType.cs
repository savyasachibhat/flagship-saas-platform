namespace SupportHub.Api.GraphQL.Types;

/// <summary>
/// A GraphQL-shaped projection of Ticket, not the domain entity itself - the same reasoning as
/// TicketResponse in the REST API (Models/Dtos/TicketDtos.cs): the domain entity's value objects
/// (TicketId, CustomerId, EmailAddress) aren't directly GraphQL-serializable without custom
/// scalar mapping, and exposing the aggregate directly would leak internal structure a GraphQL
/// client has no business depending on.
/// </summary>
public sealed record TicketType(
    Guid Id,
    Guid CustomerId,
    string Subject,
    string Description,
    string Status,
    string Priority,
    DateTime CreatedAtUtc,
    DateTime LastActivityAtUtc,
    DateTime? ClosedAtUtc,
    int CommentCount);

public sealed record CustomerType(Guid Id, string Name, string Email, DateTime CreatedAtUtc);
