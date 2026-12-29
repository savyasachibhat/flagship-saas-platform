using System.Text.Json;
using Azure.Messaging.ServiceBus;
using Microsoft.Extensions.Options;
using SupportHub.Api.Application.Abstractions;
using SupportHub.Api.Application.Billing.Events;
using SupportHub.Api.Infrastructure.Messaging.Options;

namespace SupportHub.Api.Infrastructure.Messaging;

/// <summary>
/// Real implementation, backed by the official Azure.Messaging.ServiceBus SDK. Only registered
/// when ServiceBus:ConnectionString is actually configured (see Program.cs) - not live-verified
/// in this environment (no Azure Service Bus namespace connected), same category as the
/// Elasticsearch/Azure Blob implementations elsewhere in this project.
/// </summary>
public sealed class AzureServiceBusSubscriptionEventPublisher : ISubscriptionEventPublisher, IAsyncDisposable
{
    private readonly ServiceBusOptions _options;
    private readonly ServiceBusClient _client;
    private readonly ServiceBusSender _sender;

    public AzureServiceBusSubscriptionEventPublisher(IOptions<ServiceBusOptions> options)
    {
        _options = options.Value;
        _client = new ServiceBusClient(_options.ConnectionString);
        _sender = _client.CreateSender(_options.QueueName);
    }

    public async Task PublishAsync(SubscriptionActivatedMessage message, CancellationToken cancellationToken)
    {
        var json = JsonSerializer.Serialize(message);
        var busMessage = new ServiceBusMessage(json)
        {
            ContentType = "application/json",
            CorrelationId = message.CorrelationId,
            Subject = nameof(SubscriptionActivatedMessage),
        };

        await _sender.SendMessageAsync(busMessage, cancellationToken);
    }

    public async ValueTask DisposeAsync()
    {
        await _sender.DisposeAsync();
        await _client.DisposeAsync();
    }
}
