using SupportHub.Api.Domain.Abstractions;
using SupportHub.Api.Domain.ValueObjects;

namespace SupportHub.Api.Domain.Entities;

public enum NotificationChannel
{
    Email,
    Sms,
    Push,
}

/// <summary>
/// A record of an attempted notification, written by whichever INotificationSender handled it
/// (see Infrastructure/Notifications) - exists so "did the customer actually get notified when
/// their ticket closed?" has a real, queryable answer, not just a line in an application log
/// that rotates away.
/// </summary>
public sealed class NotificationRecord : Entity<Guid>, ITenantScoped
{
    public TenantId TenantId { get; private set; }
    public NotificationChannel Channel { get; private set; }
    public string Recipient { get; private set; } = null!;
    public string Subject { get; private set; } = null!;
    public string Body { get; private set; } = null!;
    public bool Sent { get; private set; }
    public DateTime CreatedAtUtc { get; private set; }

    private NotificationRecord() { } // EF Core

    public NotificationRecord(TenantId tenantId, NotificationChannel channel, string recipient, string subject, string body, bool sent)
        : base(Guid.NewGuid())
    {
        TenantId = tenantId;
        Channel = channel;
        Recipient = recipient;
        Subject = subject;
        Body = body;
        Sent = sent;
        CreatedAtUtc = DateTime.UtcNow;
    }
}
