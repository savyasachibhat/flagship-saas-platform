using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.ChangeTracking;
using Microsoft.EntityFrameworkCore.Diagnostics;
using SupportHub.Api.Domain.Abstractions;

namespace SupportHub.Api.Infrastructure.Persistence;

/// <summary>
/// EF Core extensibility point: a SaveChangesInterceptor runs inside SaveChanges itself, after
/// change detection but before anything is sent to the database - exactly the point where
/// "turn this DELETE into an UPDATE" has to happen, since by the time SaveChanges has already
/// issued a real DELETE it's too late. Registered once in Program.cs (AddInterceptors), applies
/// to every ISoftDeletable entity automatically - nothing calling db.Remove(ticket) needs to
/// know soft-delete exists at all; the swap happens transparently beneath it.
/// </summary>
public sealed class SoftDeleteSaveChangesInterceptor : SaveChangesInterceptor
{
    public override InterceptionResult<int> SavingChanges(DbContextEventData eventData, InterceptionResult<int> result)
    {
        ConvertDeletesToSoftDeletes(eventData.Context);
        return base.SavingChanges(eventData, result);
    }

    public override ValueTask<InterceptionResult<int>> SavingChangesAsync(
        DbContextEventData eventData, InterceptionResult<int> result, CancellationToken cancellationToken = default)
    {
        ConvertDeletesToSoftDeletes(eventData.Context);
        return base.SavingChangesAsync(eventData, result, cancellationToken);
    }

    private static void ConvertDeletesToSoftDeletes(DbContext? context)
    {
        if (context is null)
        {
            return;
        }

        foreach (EntityEntry entry in context.ChangeTracker.Entries())
        {
            if (entry.State != EntityState.Deleted || entry.Entity is not ISoftDeletable softDeletable)
            {
                continue;
            }

            softDeletable.MarkDeleted();
            entry.State = EntityState.Modified;
        }
    }
}
