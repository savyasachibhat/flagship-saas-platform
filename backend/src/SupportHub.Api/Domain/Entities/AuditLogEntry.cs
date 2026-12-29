using SupportHub.Api.Domain.Abstractions;
using SupportHub.Api.Domain.ValueObjects;

namespace SupportHub.Api.Domain.Entities;

/// <summary>
/// Append-only by convention (nothing in this codebase ever updates or deletes a row here) -
/// written automatically by AuditSaveChangesInterceptor for every tracked change to an
/// ITenantScoped entity, not hand-called from application code at each call site. That's the
/// actual point of doing it as an interceptor: a developer adding a new way to modify a Ticket
/// later can't forget to also write the audit entry, because there's no separate step to forget.
/// </summary>
public sealed class AuditLogEntry : Entity<Guid>, ITenantScoped
{
    public TenantId TenantId { get; private set; }
    public string EntityName { get; private set; } = null!;
    public string EntityId { get; private set; } = null!;
    public string Action { get; private set; } = null!;
    public string? ChangesJson { get; private set; }
    public string PerformedBy { get; private set; } = null!;
    public DateTime OccurredAtUtc { get; private set; }

    private AuditLogEntry() { } // EF Core

    public AuditLogEntry(TenantId tenantId, string entityName, string entityId, string action, string? changesJson, string performedBy)
        : base(Guid.NewGuid())
    {
        TenantId = tenantId;
        EntityName = entityName;
        EntityId = entityId;
        Action = action;
        ChangesJson = changesJson;
        PerformedBy = performedBy;
        OccurredAtUtc = DateTime.UtcNow;
    }
}
