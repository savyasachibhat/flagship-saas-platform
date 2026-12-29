using SupportHub.Api.Domain.Entities;
using SupportHub.Api.Domain.ValueObjects;

namespace SupportHub.Api.Application.Abstractions;

/// <summary>
/// Simulated, not real - sending a real email/SMS/push needs a real provider account
/// (SendGrid, Twilio, Firebase...), and none is connected to this portfolio project (same "no
/// external paid service without asking" convention as 08-payments-webhooks' Stripe keys). This
/// still does real work: it writes a genuine NotificationRecord row, so "did this customer get
/// notified when their ticket closed?" has a real, queryable answer - only the actual network
/// call to a provider is faked.
/// </summary>
public interface INotificationSender
{
    Task SendAsync(TenantId tenantId, NotificationChannel channel, string recipient, string subject, string body, CancellationToken cancellationToken);
}
