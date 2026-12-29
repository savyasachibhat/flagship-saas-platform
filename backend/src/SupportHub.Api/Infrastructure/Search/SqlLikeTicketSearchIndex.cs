using Microsoft.EntityFrameworkCore;
using SupportHub.Api.Application.Abstractions;
using SupportHub.Api.Domain.Entities;
using SupportHub.Api.Domain.ValueObjects;
using SupportHub.Api.Infrastructure.Persistence;

namespace SupportHub.Api.Infrastructure.Search;

/// <summary>
/// The default, zero-extra-infrastructure search implementation - queries the same database
/// everything else uses, through the same tenant-scoped DbContext (so it's automatically
/// tenant-isolated for free, via the global query filter - no separate isolation logic needed
/// here the way the Elasticsearch implementation needs its own explicit tenant filter).
/// IndexAsync is a genuine no-op: there's no separate index to maintain, this *is* the live data.
/// </summary>
public sealed class SqlLikeTicketSearchIndex(SupportHubDbContext db) : ITicketSearchIndex
{
    public Task IndexAsync(Ticket ticket, CancellationToken cancellationToken) => Task.CompletedTask;

    public async Task<IReadOnlyList<TicketId>> SearchAsync(TenantId tenantId, string query, CancellationToken cancellationToken)
    {
        // A real bug, found live by the test that actually searched for "printer" against a
        // ticket subjected "Printer won't turn on": plain t.Subject.Contains(query) is
        // case-sensitive against EF Core's InMemory provider (and would depend entirely on the
        // database's collation against a real SQL Server - not something to leave to chance
        // for a search feature). .ToLower() on both sides translates to SQL Server's LOWER()
        // function and gives predictable, collation-independent case-insensitive matching on
        // every provider this runs against.
        var normalizedQuery = query.ToLower();

        // No explicit tenant filter here - db.Tickets already applies SupportHubDbContext's
        // global query filter for the CurrentTenantService's resolved tenant.
        return await db.Tickets
            .Where(t => t.Subject.ToLower().Contains(normalizedQuery) || t.Description.ToLower().Contains(normalizedQuery))
            .Select(t => t.Id)
            .ToListAsync(cancellationToken);
    }
}
