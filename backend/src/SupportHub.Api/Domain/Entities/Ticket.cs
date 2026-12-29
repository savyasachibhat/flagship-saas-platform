using SupportHub.Api.Domain.Abstractions;
using SupportHub.Api.Domain.Events;
using SupportHub.Api.Domain.ValueObjects;

namespace SupportHub.Api.Domain.Entities;

/// <summary>
/// The aggregate root for this project's whole DDD story. Everything that needs to stay
/// consistent as a unit - status transitions, comments, attachments, priority escalation - is
/// reached only through this type's own methods, never by reaching into its child collections
/// directly from outside (both collections are exposed read-only below specifically to make
/// that the only option, not just a convention someone could accidentally violate).
/// </summary>
public sealed class Ticket : AggregateRoot<TicketId>, ITenantScoped, ISoftDeletable
{
    // Response-time budget per priority, used by EscalateIfOverdue below - a real (if simplified
    // for a portfolio project) SLA rule, not an arbitrary number.
    private static readonly Dictionary<TicketPriority, TimeSpan> ResponseTimeBudget = new()
    {
        [TicketPriority.Low] = TimeSpan.FromHours(48),
        [TicketPriority.Medium] = TimeSpan.FromHours(24),
        [TicketPriority.High] = TimeSpan.FromHours(8),
        [TicketPriority.Urgent] = TimeSpan.FromHours(2),
    };

    private readonly List<TicketComment> _comments = [];
    private readonly List<TicketAttachment> _attachments = [];

    public TenantId TenantId { get; private set; }
    public CustomerId CustomerId { get; private set; }
    public string Subject { get; private set; } = null!;
    public string Description { get; private set; } = null!;
    public TicketStatus Status { get; private set; }
    public TicketPriority Priority { get; private set; }
    public DateTime CreatedAtUtc { get; private set; }

    /// <summary>
    /// Updated by every state-changing method below (comment, attachment, resolve, close,
    /// reopen, escalate) - a genuinely useful "sort tickets by most recently active" field for
    /// any future ticket-list UI, and it has a second, less obvious job: Comments/Attachments are
    /// owned entities (see SupportHubDbContext), tracked separately from Ticket's own scalar
    /// properties, so adding a comment alone wouldn't otherwise mark the Ticket's own row as
    /// Modified - and AuditSaveChangesInterceptor only audits entities it sees as
    /// Added/Modified/Deleted. Without this field changing too, a new comment would silently
    /// produce no audit trail at all.
    /// </summary>
    public DateTime LastActivityAtUtc { get; private set; }
    public DateTime? ClosedAtUtc { get; private set; }
    public bool IsDeleted { get; private set; }
    public DateTime? DeletedAtUtc { get; private set; }

    public IReadOnlyList<TicketComment> Comments => _comments.AsReadOnly();
    public IReadOnlyList<TicketAttachment> Attachments => _attachments.AsReadOnly();

    private Ticket() { } // EF Core - materializes via reflection, never runs app code, so the
                          // invariants below only apply to tickets created through Open()

    public static Ticket Open(TenantId tenantId, CustomerId customerId, string subject, string description, TicketPriority priority)
    {
        if (string.IsNullOrWhiteSpace(subject))
        {
            throw new ArgumentException("A ticket must have a subject.", nameof(subject));
        }

        var ticket = new Ticket
        {
            Id = TicketId.New(),
            TenantId = tenantId,
            CustomerId = customerId,
            Subject = subject,
            Description = description,
            Status = TicketStatus.Open,
            Priority = priority,
            CreatedAtUtc = DateTime.UtcNow,
            LastActivityAtUtc = DateTime.UtcNow,
        };

        ticket.Raise(new TicketCreatedDomainEvent(ticket.Id, tenantId, customerId, subject));
        return ticket;
    }

    public void AddComment(string author, string body)
    {
        if (Status == TicketStatus.Closed)
        {
            throw new InvalidOperationException($"Cannot comment on ticket {Id} - it is closed. Reopen it first.");
        }

        _comments.Add(new TicketComment(author, body));
        LastActivityAtUtc = DateTime.UtcNow;

        if (Status == TicketStatus.Resolved)
        {
            // A customer or agent commenting on a "Resolved" ticket is, in practice, saying
            // "actually, not resolved" - this is a real, if small, business rule, not an
            // arbitrary status flip.
            Status = TicketStatus.InProgress;
        }

        Raise(new TicketCommentAddedDomainEvent(Id, TenantId, CustomerId, author));
    }

    public void AddAttachment(string fileName, string contentType, long sizeInBytes, string storageKey)
    {
        _attachments.Add(new TicketAttachment(fileName, contentType, sizeInBytes, storageKey));
        LastActivityAtUtc = DateTime.UtcNow;
    }

    public void Resolve()
    {
        if (Status is TicketStatus.Resolved or TicketStatus.Closed)
        {
            throw new InvalidOperationException($"Ticket {Id} is already {Status}.");
        }

        Status = TicketStatus.Resolved;
        LastActivityAtUtc = DateTime.UtcNow;
        Raise(new TicketResolvedDomainEvent(Id, TenantId, CustomerId));
    }

    public void Close()
    {
        if (Status == TicketStatus.Closed)
        {
            throw new InvalidOperationException($"Ticket {Id} is already closed.");
        }

        Status = TicketStatus.Closed;
        ClosedAtUtc = DateTime.UtcNow;
        LastActivityAtUtc = DateTime.UtcNow;
        Raise(new TicketClosedDomainEvent(Id, TenantId, CustomerId));
    }

    public void Reopen()
    {
        if (Status != TicketStatus.Closed)
        {
            throw new InvalidOperationException($"Ticket {Id} is not closed, so it cannot be reopened.");
        }

        Status = TicketStatus.Open;
        ClosedAtUtc = null;
        LastActivityAtUtc = DateTime.UtcNow;
        Raise(new TicketReopenedDomainEvent(Id, TenantId, CustomerId));
    }

    /// <summary>
    /// Bumps priority one level if the ticket has sat Open longer than its current priority's
    /// response-time budget allows - called from a background sweep (see
    /// Infrastructure/BackgroundJobs), not from a user action, which is exactly why it takes
    /// "now" as a parameter instead of reading DateTime.UtcNow itself: a test can pass a
    /// simulated "3 days from now" without the method's own logic needing to know it's being
    /// tested, and the real caller just passes the real current time.
    /// </summary>
    public void EscalateIfOverdue(DateTime nowUtc)
    {
        if (Status != TicketStatus.Open || Priority == TicketPriority.Urgent)
        {
            return;
        }

        if (nowUtc - CreatedAtUtc < ResponseTimeBudget[Priority])
        {
            return;
        }

        Priority = Priority switch
        {
            TicketPriority.Low => TicketPriority.Medium,
            TicketPriority.Medium => TicketPriority.High,
            TicketPriority.High => TicketPriority.Urgent,
            _ => Priority,
        };

        LastActivityAtUtc = nowUtc;
        Raise(new TicketEscalatedDomainEvent(Id, TenantId, Priority));
    }

    public void MarkDeleted()
    {
        IsDeleted = true;
        DeletedAtUtc = DateTime.UtcNow;
    }
}
