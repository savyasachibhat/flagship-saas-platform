@description('Short, lowercase name used as the base for every resource name below (e.g. "supporthub"). Combined with a uniqueString suffix since Storage Accounts, Key Vaults, SQL Servers, Redis, and Service Bus namespaces all need globally-unique names.')
@minLength(3)
@maxLength(15)
param baseName string = 'supporthub'

@description('Region for most resources.')
param location string = resourceGroup().location

@description('Region for the Static Web App specifically - Static Web Apps are only available in a handful of regions, deliberately separate from the API\'s region.')
param staticWebAppLocation string = 'centralus'

@description('SQL admin login.')
param sqlAdminLogin string = 'supporthubadmin'

@secure()
@description('SQL admin password - always pass this explicitly at deploy time, e.g.: az deployment group create ... --parameters sqlAdminPassword="$env:SQL_ADMIN_PASSWORD". Never give this a default value, and never commit a real one.')
param sqlAdminPassword string

@secure()
@description('Signing key for this app\'s own JWT access/refresh tokens (Jwt:SecretKey) - 32+ chars, pass at deploy time, never commit a real one. Stored in Key Vault, never a raw App Service app setting.')
param jwtSecretKey string

@secure()
@description('Stripe secret key (Stripe:SecretKey) - leave blank to deploy with billing in the same "ready to connect, not pre-connected" degraded mode this project runs in locally (see StripeConfigurationHealthCheck). Stored in Key Vault, never a raw App Service app setting.')
param stripeSecretKey string = ''

@secure()
@description('Stripe webhook signing secret (Stripe:WebhookSecret) - same "ready to connect" default as stripeSecretKey.')
param stripeWebhookSecret string = ''

@description('App Service Plan SKU - see appService.bicep\'s own doc comment for why B1 (not F1/Free) is a real functional requirement here, not just a cost choice.')
param appServicePlanSku string = 'B1'

@description('Extra deployment slots beyond production - "staging" matches .github/workflows/ci-cd.yml\'s deploy-staging job.')
param additionalSlotNames array = ['staging']

var uniqueSuffix = uniqueString(resourceGroup().id)
// Storage Account and Key Vault names have a hard 24-char ARM limit, unlike every other resource
// type below (63+ chars) - a shorter, 8-char suffix keeps both comfortably under that limit even
// with baseName at its own 15-char max, where the full 13-char uniqueSuffix would not.
var shortSuffix = substring(uniqueSuffix, 0, 8)
var storageAccountName = toLower('${take(baseName, 10)}st${shortSuffix}')
var keyVaultName = toLower('kv-${take(baseName, 8)}-${shortSuffix}')
// ACR names are alphanumeric only (no hyphens) - same short-suffix treatment as storage/Key Vault.
var acrName = toLower('${take(baseName, 10)}acr${shortSuffix}')
var sqlServerName = toLower('${baseName}-sql-${uniqueSuffix}')
var redisName = toLower('${baseName}-redis-${uniqueSuffix}')
var serviceBusNamespaceName = toLower('${baseName}-sb-${uniqueSuffix}')
var planName = '${baseName}-plan'
var webAppName = '${baseName}-api-${uniqueSuffix}'
var staticWebAppName = '${baseName}-web-${uniqueSuffix}'

module storage 'modules/storage.bicep' = {
  name: 'storageDeploy'
  params: {
    storageAccountName: storageAccountName
    location: location
  }
}

module sql 'modules/sql.bicep' = {
  name: 'sqlDeploy'
  params: {
    sqlServerName: sqlServerName
    location: location
    adminLogin: sqlAdminLogin
    adminPassword: sqlAdminPassword
  }
}

module redis 'modules/redis.bicep' = {
  name: 'redisDeploy'
  params: {
    redisName: redisName
    location: location
  }
}

module serviceBus 'modules/serviceBus.bicep' = {
  name: 'serviceBusDeploy'
  params: {
    namespaceName: serviceBusNamespaceName
    location: location
  }
}

module acr 'modules/acr.bicep' = {
  name: 'acrDeploy'
  params: {
    registryName: acrName
    location: location
  }
}

module staticWebApp 'modules/staticWebApp.bicep' = {
  name: 'staticWebAppDeploy'
  params: {
    name: staticWebAppName
    location: staticWebAppLocation
  }
}

module keyVault 'modules/keyVault.bicep' = {
  name: 'keyVaultDeploy'
  params: {
    vaultName: keyVaultName
    location: location
    secrets: {
      'sql-connection-string': sql.outputs.connectionString
      'blob-storage-connection-string': storage.outputs.connectionString
      'redis-connection-string': redis.outputs.connectionString
      'service-bus-connection-string': serviceBus.outputs.connectionString
      'jwt-secret-key': jwtSecretKey
      'stripe-secret-key': stripeSecretKey
      'stripe-webhook-secret': stripeWebhookSecret
    }
  }
}

// Key Vault reference syntax App Service resolves itself, given the role assignment below -
// never a raw secret value in an app setting.
var vaultUri = keyVault.outputs.vaultUri
module appService 'modules/appService.bicep' = {
  name: 'appServiceDeploy'
  params: {
    planName: planName
    webAppName: webAppName
    location: location
    skuName: appServicePlanSku
    sqlConnectionStringRef: '@Microsoft.KeyVault(SecretUri=${vaultUri}secrets/sql-connection-string/)'
    blobStorageConnectionStringRef: '@Microsoft.KeyVault(SecretUri=${vaultUri}secrets/blob-storage-connection-string/)'
    redisConnectionStringRef: '@Microsoft.KeyVault(SecretUri=${vaultUri}secrets/redis-connection-string/)'
    serviceBusConnectionStringRef: '@Microsoft.KeyVault(SecretUri=${vaultUri}secrets/service-bus-connection-string/)'
    jwtSecretKeyRef: '@Microsoft.KeyVault(SecretUri=${vaultUri}secrets/jwt-secret-key/)'
    stripeSecretKeyRef: '@Microsoft.KeyVault(SecretUri=${vaultUri}secrets/stripe-secret-key/)'
    stripeWebhookSecretRef: '@Microsoft.KeyVault(SecretUri=${vaultUri}secrets/stripe-webhook-secret/)'
    corsAllowedOrigin: 'https://${staticWebApp.outputs.defaultHostname}'
    additionalSlotNames: additionalSlotNames
    acrLoginServer: acr.outputs.loginServer
  }
}

@description('Built-in "Key Vault Secrets User" role - get+list only, never set/delete. The production slot\'s own identity.')
resource keyVaultSecretsUserRole 'Microsoft.Authorization/roleDefinitions@2022-04-01' existing = {
  scope: subscription()
  name: '4633458b-17de-408a-b874-0445c86b69e6'
}

resource keyVaultRoleAssignmentProd 'Microsoft.Authorization/roleAssignments@2022-04-01' = {
  // The role assignment's own name must be computable before deployment starts, so this is built
  // from input-known values (the vault/web-app names this template itself chose), never from
  // another resource's runtime output (e.g. a principalId) the way the assignment's principalId
  // below legitimately is.
  name: guid(keyVaultName, webAppName, 'prod')
  scope: resourceGroup()
  properties: {
    roleDefinitionId: keyVaultSecretsUserRole.id
    principalId: appService.outputs.principalId
    principalType: 'ServicePrincipal'
  }
}

resource keyVaultRoleAssignmentSlots 'Microsoft.Authorization/roleAssignments@2022-04-01' = [for (slotName, i) in additionalSlotNames: {
  name: guid(keyVaultName, webAppName, slotName)
  scope: resourceGroup()
  properties: {
    roleDefinitionId: keyVaultSecretsUserRole.id
    principalId: appService.outputs.slotPrincipalIds[i]
    principalType: 'ServicePrincipal'
  }
}]

@description('Built-in "AcrPull" role - lets the App Service\'s managed identity pull images without an admin username/password (see acr.bicep\'s adminUserEnabled: false).')
resource acrPullRole 'Microsoft.Authorization/roleDefinitions@2022-04-01' existing = {
  scope: subscription()
  name: '7f951dda-4ed3-4680-a7ca-43fe172d538d'
}

resource acrRoleAssignmentProd 'Microsoft.Authorization/roleAssignments@2022-04-01' = {
  name: guid(acrName, webAppName, 'prod')
  scope: resourceGroup()
  properties: {
    roleDefinitionId: acrPullRole.id
    principalId: appService.outputs.principalId
    principalType: 'ServicePrincipal'
  }
}

resource acrRoleAssignmentSlots 'Microsoft.Authorization/roleAssignments@2022-04-01' = [for (slotName, i) in additionalSlotNames: {
  name: guid(acrName, webAppName, slotName)
  scope: resourceGroup()
  properties: {
    roleDefinitionId: acrPullRole.id
    principalId: appService.outputs.slotPrincipalIds[i]
    principalType: 'ServicePrincipal'
  }
}]

output apiUrl string = 'https://${appService.outputs.defaultHostName}'
output frontendUrl string = 'https://${staticWebApp.outputs.defaultHostname}'
output sqlServerFqdn string = sql.outputs.serverFqdn
output storageAccountName string = storage.outputs.storageAccountName
output keyVaultName string = keyVault.outputs.vaultName
output redisName string = redisName
output serviceBusNamespaceName string = serviceBusNamespaceName
output acrLoginServer string = acr.outputs.loginServer
