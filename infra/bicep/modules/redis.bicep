@description('Name of the Azure Cache for Redis instance - must be globally unique (it becomes part of a public hostname, <name>.redis.cache.windows.net).')
param redisName string

@description('Region to deploy into.')
param location string

resource redis 'Microsoft.Cache/redis@2023-08-01' = {
  name: redisName
  location: location
  properties: {
    // Basic C0 (250MB, no SLA, no replication) - the cheapest tier that exists. The app's own
    // CacheResiliencePipeline (circuit breaker + timeout, see the main README's "Caching"
    // section and bugs #9-10) already treats Redis as something that can legitimately be
    // unreachable without the app itself failing, so Basic's lack of an SLA is an acceptable
    // tradeoff for a portfolio demo, not a real production choice.
    sku: {
      name: 'Basic'
      family: 'C'
      capacity: 0
    }
    minimumTlsVersion: '1.2'
    enableNonSslPort: false
  }
}

@description('Stored into Key Vault by the keyVault module, never placed directly into an App Service app setting. Matches the app\'s own ConnectionStrings:Redis shape (host:port,password=...,ssl=True,abortConnect=false), same abortConnect/timeout settings already proven live in appsettings.json.')
@secure()
output connectionString string = '${redis.properties.hostName}:${redis.properties.sslPort},password=${redis.listKeys().primaryKey},ssl=True,abortConnect=false,connectTimeout=1000,syncTimeout=1000,connectRetry=1'
