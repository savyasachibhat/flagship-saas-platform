namespace SupportHub.Api.Infrastructure.Messaging.Options;

/// <summary>"Ready to connect, not pre-connected" - blank by default; InMemorySubscriptionEventPublisher/consumer are used instead until a real connection string is configured.</summary>
public class ServiceBusOptions
{
    public const string SectionName = "ServiceBus";

    public string ConnectionString { get; set; } = "";
    public string QueueName { get; set; } = "supporthub-subscription-events";
}
