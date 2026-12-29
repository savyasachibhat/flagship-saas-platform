using SupportHub.Api.Domain.Abstractions;

namespace SupportHub.Api.Domain.Entities;

/// <summary>
/// Part of the Ticket aggregate, not its own aggregate root - there's no TicketCommentsController
/// or repository for this type; it only ever exists loaded as part of its parent Ticket (see
/// Ticket.AddComment), consistent with the aggregate boundary Ticket itself enforces.
/// </summary>
public sealed class TicketComment : Entity<Guid>
{
    public string Author { get; private set; } = null!;
    public string Body { get; private set; } = null!;
    public DateTime CreatedAtUtc { get; private set; }

    private TicketComment() { } // EF Core

    internal TicketComment(string author, string body)
        : base(Guid.NewGuid())
    {
        Author = author;
        Body = body;
        CreatedAtUtc = DateTime.UtcNow;
    }
}
