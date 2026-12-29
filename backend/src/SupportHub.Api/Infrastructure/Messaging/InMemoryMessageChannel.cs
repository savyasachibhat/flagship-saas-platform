using System.Threading.Channels;

namespace SupportHub.Api.Infrastructure.Messaging;

/// <summary>
/// The default message bus - a real, working, in-process substitute for Azure Service Bus, not a
/// no-op stub. Registered as a singleton so InMemorySubscriptionEventPublisher (writer) and
/// SubscriptionEventConsumer (reader) share the exact same channel. Used whenever
/// ServiceBus:ConnectionString isn't configured - same "ready to connect, not pre-connected"
/// pattern as Blob Storage/Elasticsearch/Stripe/Redis, except this one is a fully functional
/// local substitute rather than a degraded/disabled mode, closer to 06-order-events' InMemoryEventBus.
/// </summary>
public sealed class InMemoryMessageChannel
{
    private readonly Channel<string> _channel = Channel.CreateUnbounded<string>();

    public ChannelWriter<string> Writer => _channel.Writer;
    public ChannelReader<string> Reader => _channel.Reader;
}
