using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.ChangeTracking;
using Microsoft.EntityFrameworkCore.Diagnostics;
using SupportHub.Api.Application.Abstractions;
using SupportHub.Api.Domain.Abstractions;
using SupportHub.Api.Domain.Entities;

namespace SupportHub.Api.Infrastructure.Persistence;

/// <summary>
/// Writes an AuditLogEntry for every tracked change to a tenant-scoped entity, automatically -
/// nobody calling TicketsController or any future endpoint has to remember to also call an
/// "AuditService.Log(...)" method, because there's no separate step for them to forget. Must run
/// BEFORE SoftDeleteSaveChangesInterceptor (registration order in Program.cs) - by the time that
/// interceptor has flipped a Deleted entry to Modified so EF issues an UPDATE instead of a
/// DELETE, this interceptor would otherwise see "Modified" and record the wrong action; running
/// first means it reads the real, original intent (Added/Modified/Deleted) before anything else
/// changes the entry's State.
/// </summary>
public sealed class AuditSaveChangesInterceptor(ICurrentUserService currentUser) : SaveChangesInterceptor
{
    public override InterceptionResult<int> SavingChanges(DbContextEventData eventData, InterceptionResult<int> result)
    {
        WriteAuditEntries(eventData.Context);
        return base.SavingChanges(eventData, result);
    }

    public override ValueTask<InterceptionResult<int>> SavingChangesAsync(
        DbContextEventData eventData, InterceptionResult<int> result, CancellationToken cancellationToken = default)
    {
        WriteAuditEntries(eventData.Context);
        return base.SavingChangesAsync(eventData, result, cancellationToken);
    }

    private void WriteAuditEntries(DbContext? context)
    {
        if (context is null)
        {
            return;
        }

        // ToList() - iterating ChangeTracker.Entries() while context.Add() (below) mutates the
        // tracker underneath it would be modifying a collection while enumerating it.
        var entries = context.ChangeTracker.Entries()
            .Where(e => e.Entity is ITenantScoped && e.Entity is not AuditLogEntry)
            .Where(e => e.State is EntityState.Added or EntityState.Modified or EntityState.Deleted)
            .ToList();

        foreach (var entry in entries)
        {
            var tenantScoped = (ITenantScoped)entry.Entity;
            var action = entry.State.ToString();
            var entityName = entry.Entity.GetType().Name;
            var entityId = entry.Property("Id").CurrentValue?.ToString() ?? "unknown";

            string? changesJson = entry.State == EntityState.Modified
                ? JsonSerializer.Serialize(entry.Properties
                    .Where(p => p.IsModified)
                    .ToDictionary(p => p.Metadata.Name, p => new { Old = p.OriginalValue, New = p.CurrentValue }))
                : null;

            context.Add(new AuditLogEntry(tenantScoped.TenantId, entityName, entityId, action, changesJson, currentUser.UserName));
        }
    }
}
