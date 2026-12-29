using System.Text.Json;
using SupportHub.Api.Application.Abstractions;
using SupportHub.Api.Application.Billing.Events;

namespace SupportHub.Api.Infrastructure.Messaging;

public sealed class InMemorySubscriptionEventPublisher(InMemoryMessageChannel channel) : ISubscriptionEventPublisher
{
    public async Task PublishAsync(SubscriptionActivatedMessage message, CancellationToken cancellationToken)
    {
        var json = JsonSerializer.Serialize(message);
        await channel.Writer.WriteAsync(json, cancellationToken);
    }
}
