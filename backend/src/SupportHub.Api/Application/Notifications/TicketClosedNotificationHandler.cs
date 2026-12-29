using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using SupportHub.Api.Application.Abstractions;
using SupportHub.Api.Domain.Entities;
using SupportHub.Api.Domain.Events;
using SupportHub.Api.Infrastructure.Persistence;
using SupportHub.Api.Infrastructure.Tenancy;

namespace SupportHub.Api.Application.Notifications;

public sealed class TicketClosedNotificationHandler(
    IServiceScopeFactory scopeFactory, INotificationSender notificationSender)
    : IDomainEventHandler<TicketClosedDomainEvent>
{
    public async Task HandleAsync(TicketClosedDomainEvent domainEvent, CancellationToken cancellationToken)
    {
        // Its own fresh scope for this read too - same reentrancy reason as
        // SimulatedNotificationSender; this handler also runs from inside the originating
        // DbContext's SavedChangesAsync callback.
        using var scope = scopeFactory.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<SupportHubDbContext>();
        var tenantService = scope.ServiceProvider.GetRequiredService<CurrentTenantService>();
        tenantService.Set(domainEvent.TenantId);

        var customer = await db.Customers.FirstOrDefaultAsync(c => c.Id == domainEvent.CustomerId, cancellationToken);
        if (customer is null)
        {
            return; // customer was soft-deleted between the ticket closing and this handler running - nothing to notify
        }

        await notificationSender.SendAsync(
            domainEvent.TenantId,
            NotificationChannel.Email,
            customer.Email.Value,
            "Your support ticket has been closed",
            $"Hi {customer.Name}, your ticket has been marked as closed. Reply to reopen it if the issue isn't actually resolved.",
            cancellationToken);
    }
}
