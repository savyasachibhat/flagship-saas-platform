@description('Name of the Service Bus namespace - must be globally unique (it becomes part of a public hostname, <name>.servicebus.windows.net).')
param namespaceName string

@description('Region to deploy into.')
param location string

@description('Name of the queue - matches the app\'s own ServiceBusOptions.QueueName default (appsettings.json\'s ServiceBus:QueueName).')
param queueName string = 'supporthub-subscription-events'

resource namespace 'Microsoft.ServiceBus/namespaces@2022-10-01-preview' = {
  name: namespaceName
  location: location
  sku: {
    // Basic - cheapest tier, queues only (no topics/subscriptions, no sessions) - sufficient
    // since the app only ever publishes to this one queue (see OutboxDispatcher /
    // AzureServiceBusSubscriptionEventPublisher). Standard/Premium would only be needed for
    // topics or higher throughput, neither of which this project uses.
    name: 'Basic'
    tier: 'Basic'
  }
}

resource queue 'Microsoft.ServiceBus/namespaces/queues@2022-10-01-preview' = {
  parent: namespace
  name: queueName
  properties: {
    // Matches the outbox pattern's own at-least-once delivery expectation (see the main README's
    // "Queues and background jobs" section) - a message is only removed once SubscriptionEventConsumer
    // explicitly completes it, never on a bare receive.
    lockDuration: 'PT1M'
    maxDeliveryCount: 10
  }
}

@description('Stored into Key Vault by the keyVault module, never placed directly into an App Service app setting. Uses the namespace\'s own RootManageSharedAccessKey - fine for a portfolio demo; a real production setup would scope a dedicated Send/Listen-only SAS rule per role instead.')
@secure()
output connectionString string = listKeys('${namespace.id}/AuthorizationRules/RootManageSharedAccessKey', '2022-10-01-preview').primaryConnectionString
