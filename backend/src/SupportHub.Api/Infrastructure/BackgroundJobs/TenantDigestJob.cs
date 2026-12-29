using Microsoft.EntityFrameworkCore;
using SupportHub.Api.Application.Abstractions;
using SupportHub.Api.Domain.Entities;
using SupportHub.Api.Domain.ValueObjects;
using SupportHub.Api.Infrastructure.Persistence;
using SupportHub.Api.Infrastructure.Tenancy;

namespace SupportHub.Api.Infrastructure.BackgroundJobs;

/// <summary>
/// A Hangfire recurring job (registered in Program.cs, "tenant-daily-digest", Cron.Daily) - a
/// deliberately different tool than TicketEscalationSweepService's plain BackgroundService timer
/// loop, to show both patterns rather than picking one everywhere. A raw timer loop is enough for
/// "check something every N seconds with no real scheduling story"; a proper job scheduler earns
/// its keep once you want cron-style scheduling, a dashboard, retries, and the ability to trigger
/// a run manually - all real Hangfire features, not re-implemented here.
///
/// Reuses the exact same "fresh discovery scope, then one real per-tenant scope with
/// CurrentTenantService.Set()" pattern TicketEscalationSweepService already established - a
/// background job has no HTTP request to resolve tenant from, the same problem both have.
/// </summary>
public class TenantDigestJob(IServiceScopeFactory scopeFactory, INotificationSender notificationSender, ILogger<TenantDigestJob> logger)
{
    public async Task RunAsync(CancellationToken cancellationToken)
    {
        using var discoveryScope = scopeFactory.CreateScope();
        var tenantIds = await discoveryScope.ServiceProvider.GetRequiredService<SupportHubDbContext>()
            .Tenants.Select(t => t.Id).ToListAsync(cancellationToken);

        foreach (var tenantId in tenantIds)
        {
            await RunForTenantAsync(tenantId, cancellationToken);
        }
    }

    private async Task RunForTenantAsync(TenantId tenantId, CancellationToken cancellationToken)
    {
        using var scope = scopeFactory.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<SupportHubDbContext>();
        scope.ServiceProvider.GetRequiredService<CurrentTenantService>().Set(tenantId);

        var since = DateTime.UtcNow.AddHours(-24);
        var opened = await db.Tickets.CountAsync(t => t.CreatedAtUtc >= since, cancellationToken);
        var closed = await db.Tickets.CountAsync(t => t.ClosedAtUtc != null && t.ClosedAtUtc >= since, cancellationToken);

        if (opened == 0 && closed == 0)
        {
            return;
        }

        var tenantAdmin = await db.Users
            .Include(u => u.UserRoles).ThenInclude(ur => ur.Role)
            .FirstOrDefaultAsync(u => u.UserRoles.Any(ur => ur.Role.Name == "TenantAdmin"), cancellationToken);

        if (tenantAdmin is null)
        {
            logger.LogWarning("Tenant {TenantId} has no TenantAdmin user yet - skipping its daily digest", tenantId);
            return;
        }

        await notificationSender.SendAsync(
            tenantId,
            NotificationChannel.Email,
            tenantAdmin.Email.Value,
            "Your daily SupportHub digest",
            $"In the last 24 hours: {opened} ticket(s) opened, {closed} ticket(s) closed.",
            cancellationToken);
    }
}
