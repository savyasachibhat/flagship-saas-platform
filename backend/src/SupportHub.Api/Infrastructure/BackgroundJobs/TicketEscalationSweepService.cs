using Microsoft.EntityFrameworkCore;
using SupportHub.Api.Infrastructure.Observability;
using SupportHub.Api.Infrastructure.Persistence;
using SupportHub.Api.Infrastructure.Tenancy;

namespace SupportHub.Api.Infrastructure.BackgroundJobs;

/// <summary>
/// Periodically checks every tenant's Open tickets against Ticket.EscalateIfOverdue - without
/// this, that method (and the TicketEscalatedDomainEvent/TicketEscalatedNotificationHandler
/// pipeline built for it) would be unreachable from any real code path, only ever exercised
/// directly by a unit test. A real deployment would likely run this hourly, not every 60
/// seconds - short here specifically so the behavior is actually observable while running the
/// API locally for a demo, not something that would need hours of real wall-clock time to see.
/// </summary>
public sealed class TicketEscalationSweepService(IServiceScopeFactory scopeFactory, SupportHubMetrics metrics, ILogger<TicketEscalationSweepService> logger)
    : BackgroundService
{
    private static readonly TimeSpan SweepInterval = TimeSpan.FromSeconds(60);

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        using var timer = new PeriodicTimer(SweepInterval);

        do
        {
            try
            {
                await SweepAllTenantsAsync(stoppingToken);
            }
            catch (Exception ex)
            {
                logger.LogError(ex, "Ticket escalation sweep failed - will retry on the next interval");
            }
        }
        while (await timer.WaitForNextTickAsync(stoppingToken));
    }

    private async Task SweepAllTenantsAsync(CancellationToken cancellationToken)
    {
        // A fresh, top-level scope for discovering tenants - CurrentTenantService on this scope
        // is never Set(), so Tenant itself (not ITenantScoped) is the only thing safely
        // queryable from it; everything else below gets its own per-tenant scope instead.
        using var discoveryScope = scopeFactory.CreateScope();
        var tenantIds = await discoveryScope.ServiceProvider.GetRequiredService<SupportHubDbContext>()
            .Tenants.Select(t => t.Id).ToListAsync(cancellationToken);

        foreach (var tenantId in tenantIds)
        {
            using var scope = scopeFactory.CreateScope();
            var db = scope.ServiceProvider.GetRequiredService<SupportHubDbContext>();
            scope.ServiceProvider.GetRequiredService<CurrentTenantService>().Set(tenantId);

            var openTickets = await db.Tickets.Where(t => t.Status == Domain.ValueObjects.TicketStatus.Open).ToListAsync(cancellationToken);
            var now = DateTime.UtcNow;
            foreach (var ticket in openTickets)
            {
                var priorityBefore = ticket.Priority;
                ticket.EscalateIfOverdue(now);
                if (ticket.Priority != priorityBefore)
                {
                    metrics.RecordTicketEscalated();
                }
            }

            await db.SaveChangesAsync(cancellationToken);
        }
    }
}
