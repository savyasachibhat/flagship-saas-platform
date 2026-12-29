using SupportHub.Api.Application.Billing.Events;

namespace SupportHub.Api.Application.Abstractions;

public interface ISubscriptionEventPublisher
{
    Task PublishAsync(SubscriptionActivatedMessage message, CancellationToken cancellationToken);
}
