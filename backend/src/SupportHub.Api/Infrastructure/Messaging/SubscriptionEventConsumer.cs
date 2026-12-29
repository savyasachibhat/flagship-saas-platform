using System.Text.Json;
using Azure.Messaging.ServiceBus;
using Microsoft.Extensions.Options;
using SupportHub.Api.Application.Abstractions;
using SupportHub.Api.Application.Billing.Events;
using SupportHub.Api.Domain.Entities;
using SupportHub.Api.Domain.ValueObjects;
using SupportHub.Api.Infrastructure.Messaging.Options;

namespace SupportHub.Api.Infrastructure.Messaging;

/// <summary>
/// The consumer side of the outbox + message bus pipeline: OutboxDispatcher publishes a
/// SubscriptionActivatedMessage once a tenant's checkout completes; this is what actually reacts
/// to it, sending a welcome notification. Branches on whether a real Azure Service Bus connection
/// is configured - the real ServiceBusProcessor and the in-memory channel reader both funnel into
/// the exact same HandleMessageAsync, so the business logic is identical either way; only how the
/// message arrives differs.
/// </summary>
public sealed class SubscriptionEventConsumer(
    IServiceScopeFactory scopeFactory, IOptions<ServiceBusOptions> serviceBusOptions, InMemoryMessageChannel inMemoryChannel, ILogger<SubscriptionEventConsumer> logger)
    : BackgroundService
{
    private ServiceBusClient? _client;
    private ServiceBusProcessor? _processor;

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        var options = serviceBusOptions.Value;
        if (!string.IsNullOrWhiteSpace(options.ConnectionString))
        {
            await RunAzureServiceBusAsync(options, stoppingToken);
        }
        else
        {
            await RunInMemoryAsync(stoppingToken);
        }
    }

    private async Task RunAzureServiceBusAsync(ServiceBusOptions options, CancellationToken stoppingToken)
    {
        _client = new ServiceBusClient(options.ConnectionString);
        _processor = _client.CreateProcessor(options.QueueName, new ServiceBusProcessorOptions());

        _processor.ProcessMessageAsync += async args =>
        {
            await HandleMessageAsync(args.Message.Body.ToString(), args.CancellationToken);
            await args.CompleteMessageAsync(args.Message, args.CancellationToken);
        };
        _processor.ProcessErrorAsync += args =>
        {
            logger.LogError(args.Exception, "Azure Service Bus processor error for {Queue}", options.QueueName);
            return Task.CompletedTask;
        };

        await _processor.StartProcessingAsync(stoppingToken);
        try
        {
            await Task.Delay(Timeout.Infinite, stoppingToken);
        }
        catch (OperationCanceledException)
        {
            // Expected on shutdown.
        }
        finally
        {
            await _processor.StopProcessingAsync(CancellationToken.None);
        }
    }

    private async Task RunInMemoryAsync(CancellationToken stoppingToken)
    {
        await foreach (var json in inMemoryChannel.Reader.ReadAllAsync(stoppingToken))
        {
            await HandleMessageAsync(json, stoppingToken);
        }
    }

    private async Task HandleMessageAsync(string json, CancellationToken cancellationToken)
    {
        try
        {
            var message = JsonSerializer.Deserialize<SubscriptionActivatedMessage>(json)
                ?? throw new InvalidOperationException("SubscriptionActivatedMessage payload deserialized to null.");

            using var scope = scopeFactory.CreateScope();
            var notificationSender = scope.ServiceProvider.GetRequiredService<INotificationSender>();

            await notificationSender.SendAsync(
                new TenantId(message.TenantId),
                NotificationChannel.Email,
                message.BillingEmail,
                $"Welcome to the {message.PlanName} plan",
                $"Your SupportHub subscription is now active on the {message.PlanName} plan. Thanks for upgrading!",
                cancellationToken);
        }
        catch (Exception ex)
        {
            logger.LogError(ex, "Failed to handle SubscriptionActivatedMessage: {Payload}", json);
        }
    }

    public override async Task StopAsync(CancellationToken cancellationToken)
    {
        await base.StopAsync(cancellationToken);
        if (_processor is not null)
        {
            await _processor.DisposeAsync();
        }
        if (_client is not null)
        {
            await _client.DisposeAsync();
        }
    }
}
