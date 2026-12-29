using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using SupportHub.Api.Application.Abstractions;
using SupportHub.Api.Domain.Entities;
using SupportHub.Api.Domain.ValueObjects;
using SupportHub.Api.Infrastructure.Persistence;
using SupportHub.Api.Infrastructure.Tenancy;

namespace SupportHub.Api.Infrastructure.Notifications;

/// <summary>
/// Deliberately creates its OWN DI scope (and with it, its own SupportHubDbContext instance)
/// rather than taking SupportHubDbContext as a constructor dependency - this runs from inside
/// DomainEventDispatchInterceptor's SavedChangesAsync callback, which fires on the SAME
/// DbContext instance that's still mid-SaveChangesAsync call. Confirmed directly (a throwaway
/// console repro, not assumed) that calling SaveChangesAsync again on that same instance from
/// inside its own SavedChangesAsync causes genuine infinite recursion - SavedChangesAsync fires
/// again after the nested save completes, which saves again, forever, ending in a real
/// StackOverflowException. A fresh scope's own independent DbContext has no such problem; its
/// SaveChangesAsync call is entirely its own, unrelated call stack.
/// </summary>
public sealed class SimulatedNotificationSender(IServiceScopeFactory scopeFactory, ILogger<SimulatedNotificationSender> logger)
    : INotificationSender
{
    public async Task SendAsync(TenantId tenantId, NotificationChannel channel, string recipient, string subject, string body, CancellationToken cancellationToken)
    {
        using var scope = scopeFactory.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<SupportHubDbContext>();
        var tenantService = scope.ServiceProvider.GetRequiredService<CurrentTenantService>();
        tenantService.Set(tenantId);

        logger.LogInformation(
            "Simulated {Channel} notification to {Recipient}: {Subject}", channel, recipient, subject);

        db.Notifications.Add(new NotificationRecord(tenantId, channel, recipient, subject, body, sent: true));
        await db.SaveChangesAsync(cancellationToken);
    }
}
