@description('Name of the Key Vault - must be globally unique, 3-24 chars. Kept deliberately short (see main.bicep\'s shortSuffix) since 24 chars is a hard ARM limit, unlike most other resource types here.')
@minLength(3)
@maxLength(24)
param vaultName string

@description('Region to deploy into.')
param location string

@description('Secret name -> value pairs to create. Values come from the other modules\' own @secure() outputs (sql/storage/redis/serviceBus connection strings) or deploy-time @secure() parameters (JWT secret key, Stripe keys) - never a literal in this file.')
@secure()
param secrets object

resource vault 'Microsoft.KeyVault/vaults@2023-07-01' = {
  name: vaultName
  location: location
  properties: {
    tenantId: tenant().tenantId
    sku: {
      family: 'A'
      name: 'standard'
    }
    // RBAC, not the legacy access-policy model - the appService module's system-assigned
    // identity gets the built-in "Key Vault Secrets User" role (read-only, get+list) via a
    // roleAssignment in main.bicep, after both this vault and the web app exist.
    enableRbacAuthorization: true
  }
}

resource vaultSecrets 'Microsoft.KeyVault/vaults/secrets@2023-07-01' = [for item in items(secrets): {
  parent: vault
  name: item.key
  properties: {
    value: item.value
  }
}]

output vaultUri string = vault.properties.vaultUri
output vaultId string = vault.id
output vaultName string = vault.name
