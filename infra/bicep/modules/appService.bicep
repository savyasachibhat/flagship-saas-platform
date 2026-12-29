@description('Name of the App Service Plan.')
param planName string

@description('Name of the Web App (API) - becomes part of the default URL, <name>.azurewebsites.net.')
param webAppName string

@description('Region to deploy into.')
param location string

@description('B1 is the minimum tier that supports Always On, which this app genuinely needs - it runs Hangfire, an outbox dispatcher, a Service Bus consumer, and a ticket-escalation sweep as hosted services, all of which stop running the moment the Free/Shared tiers idle-unload the app after inactivity. This is a real functional requirement, not just a nice-to-have (see the main README\'s "Queues and background jobs" / "Observability" sections for what those hosted services do).')
@allowed(['B1', 'B2', 'P1v3'])
param skuName string = 'B1'

@description('Azure Container Registry login server (e.g. "supporthubacr1234.azurecr.io") - see acr.bicep\'s own doc comment for why this is a container deployment, not a code-based one: Azure App Service\'s Linux runtime stack list doesn\'t yet include .NET 11 as a built-in option.')
param acrLoginServer string

@description('Image tag to deploy - .github/workflows/ci-cd.yml pushes a new tag per build; defaults to "latest" for a manual first deploy.')
param imageTag string = 'latest'

@description('Key Vault reference strings (e.g. "@Microsoft.KeyVault(SecretUri=https://<vault>.vault.azure.net/secrets/sql-connection-string/)") - never a raw secret value. App Service resolves these itself via the identity granted below; no code change needed on the app\'s side; it reads ConnectionStrings__DefaultConnection exactly like any other app setting.')
param sqlConnectionStringRef string
param blobStorageConnectionStringRef string
param redisConnectionStringRef string
param serviceBusConnectionStringRef string
@secure()
param jwtSecretKeyRef string
@secure()
param stripeSecretKeyRef string
@secure()
param stripeWebhookSecretRef string

@description('The deployed frontend\'s own origin (the Static Web App\'s default hostname) - without this, the deployed frontend would hit the exact same "No Access-Control-Allow-Origin" failure documented as bug #13 in the main README, just against the real deployed origin instead of localhost:4200.')
param corsAllowedOrigin string

@description('Deployment slot names beyond the default production slot - "staging" matches .github/workflows/ci-cd.yml\'s deploy-staging job, which deploys here before the production slot swap.')
param additionalSlotNames array = ['staging']

var commonAppSettings = [
  { name: 'ASPNETCORE_ENVIRONMENT', value: 'Production' }
  { name: 'ConnectionStrings__DefaultConnection', value: sqlConnectionStringRef }
  { name: 'ConnectionStrings__Redis', value: redisConnectionStringRef }
  { name: 'BlobStorage__ConnectionString', value: blobStorageConnectionStringRef }
  { name: 'ServiceBus__ConnectionString', value: serviceBusConnectionStringRef }
  { name: 'Jwt__SecretKey', value: jwtSecretKeyRef }
  { name: 'Stripe__SecretKey', value: stripeSecretKeyRef }
  { name: 'Stripe__WebhookSecret', value: stripeWebhookSecretRef }
  { name: 'Cors__AllowedOrigins__0', value: corsAllowedOrigin }
  { name: 'WEBSITES_PORT', value: '8080' }
]

resource plan 'Microsoft.Web/serverfarms@2022-03-01' = {
  name: planName
  location: location
  sku: {
    name: skuName
  }
  kind: 'linux'
  properties: {
    reserved: true // required for Linux plans
  }
}

resource webApp 'Microsoft.Web/sites@2022-03-01' = {
  name: webAppName
  location: location
  identity: {
    // System-assigned, not user-assigned - this identity exists only to read secrets from this
    // app's own Key Vault via the roleAssignment in main.bicep, nothing shared across resources.
    type: 'SystemAssigned'
  }
  properties: {
    serverFarmId: plan.id
    httpsOnly: true
    siteConfig: {
      linuxFxVersion: 'DOCKER|${acrLoginServer}/supporthub-api:${imageTag}'
      acrUseManagedIdentityCreds: true // pulls via the system-assigned identity above (granted AcrPull in main.bicep), never an admin user/password
      alwaysOn: true // see the skuName doc comment above - this app genuinely needs it, not optional
      appSettings: commonAppSettings
    }
  }
}

resource slots 'Microsoft.Web/sites/slots@2022-03-01' = [for slotName in additionalSlotNames: {
  parent: webApp
  name: slotName
  location: location
  identity: {
    type: 'SystemAssigned'
  }
  properties: {
    serverFarmId: plan.id
    httpsOnly: true
    siteConfig: {
      linuxFxVersion: 'DOCKER|${acrLoginServer}/supporthub-api:${imageTag}'
      acrUseManagedIdentityCreds: true
      alwaysOn: true
      appSettings: concat(commonAppSettings, [
        { name: 'ASPNETCORE_ENVIRONMENT', value: 'Staging' }
      ])
    }
  }
}]

output webAppName string = webApp.name
output defaultHostName string = webApp.properties.defaultHostName
output principalId string = webApp.identity.principalId
@description('Slot principal ids, same order as additionalSlotNames - each slot has its own system-assigned identity, distinct from the production slot\'s.')
output slotPrincipalIds array = [for (slotName, i) in additionalSlotNames: slots[i].identity.principalId]
