@description('Name of the Azure Container Registry - must be globally unique, alphanumeric only (no hyphens), 5-50 chars.')
param registryName string

@description('Region to deploy into.')
param location string

// Found while validating this IaC with Terraform (see the main README's IaC notes): the Azure App
// Service Linux runtime stack list does not yet include a built-in "DOTNETCORE|11.0" code-based
// deployment option - the app's own published binaries genuinely require the .NET 11 ASP.NET Core
// runtime, so pinning 10.0 instead would be factually wrong, not just a style choice, and would
// fail to start on real Azure. A custom container - already built and CI-verified in this
// project's own Dockerfile/docker-compose/CI phases - sidesteps the gap entirely: the exact same
// image that passes the docker-e2e CI job is what gets deployed here.
resource registry 'Microsoft.ContainerRegistry/registries@2023-07-01' = {
  name: registryName
  location: location
  sku: {
    // Basic - cheapest tier (10GB storage, no geo-replication, no private endpoints) - plenty for
    // one image, one portfolio demo.
    name: 'Basic'
  }
  properties: {
    // No admin user/password - the App Service pulls using its own system-assigned managed
    // identity (granted "AcrPull" in main.bicep), the same RBAC-not-credentials pattern already
    // used for Key Vault access in this file set.
    adminUserEnabled: false
  }
}

output loginServer string = registry.properties.loginServer
output registryId string = registry.id
output registryName string = registry.name
