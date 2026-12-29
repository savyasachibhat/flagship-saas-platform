# Terraform re-implementation of ../bicep's resources - same infrastructure, different tool, same
# deliberate difference from the Bicep version Bicep itself documents: Terraform owns the resource
# group's whole lifecycle itself (the more typical Terraform pattern), where Bicep assumes it
# already exists (created via `az group create` before deploying).

resource "random_string" "suffix" {
  length  = 8
  special = false
  upper   = false
}

resource "azurerm_resource_group" "main" {
  name     = "rg-${var.base_name}"
  location = var.location
}

# --- Storage (ticket attachments) ---

resource "azurerm_storage_account" "main" {
  name                            = "${var.base_name}st${random_string.suffix.result}"
  resource_group_name             = azurerm_resource_group.main.name
  location                        = azurerm_resource_group.main.location
  account_tier                    = "Standard"
  account_replication_type        = "LRS"
  account_kind                    = "StorageV2"
  min_tls_version                 = "TLS1_2"
  allow_nested_items_to_be_public = false
}

resource "azurerm_storage_container" "ticket_attachments" {
  name                  = "ticket-attachments"
  storage_account_id    = azurerm_storage_account.main.id
  container_access_type = "private"
}

# --- SQL (serverless, free-offer-eligible) ---

resource "azurerm_mssql_server" "main" {
  name                         = "${var.base_name}-sql-${random_string.suffix.result}"
  resource_group_name          = azurerm_resource_group.main.name
  location                     = azurerm_resource_group.main.location
  version                      = "12.0"
  administrator_login          = var.sql_admin_login
  administrator_login_password = var.sql_admin_password
  minimum_tls_version          = "1.2"
}

resource "azurerm_mssql_firewall_rule" "allow_azure_services" {
  name             = "AllowAllWindowsAzureIps"
  server_id        = azurerm_mssql_server.main.id
  start_ip_address = "0.0.0.0"
  end_ip_address   = "0.0.0.0"
}

resource "azurerm_mssql_database" "main" {
  name                        = "SupportHubDb"
  server_id                   = azurerm_mssql_server.main.id
  sku_name                    = "GP_S_Gen5_1"
  min_capacity                = 0.5
  auto_pause_delay_in_minutes = 60
}

# --- Redis (distributed cache) ---

resource "azurerm_redis_cache" "main" {
  name                = "${var.base_name}-redis-${random_string.suffix.result}"
  resource_group_name = azurerm_resource_group.main.name
  location            = azurerm_resource_group.main.location
  # Basic C0 (250MB, no SLA, no replication) - the cheapest tier that exists. The app's own
  # CacheResiliencePipeline (circuit breaker + timeout, see the main README's "Caching" section
  # and bugs #9-10) already treats Redis as something that can legitimately be unreachable
  # without the app itself failing, so Basic's lack of an SLA is acceptable for a portfolio demo.
  capacity             = 0
  family               = "C"
  sku_name             = "Basic"
  minimum_tls_version  = "1.2"
  non_ssl_port_enabled = false
}

# --- Service Bus (outbox -> message bus) ---

resource "azurerm_servicebus_namespace" "main" {
  name                = "${var.base_name}-sb-${random_string.suffix.result}"
  resource_group_name = azurerm_resource_group.main.name
  location            = azurerm_resource_group.main.location
  # Basic - cheapest tier, queues only (no topics/subscriptions, no sessions) - sufficient since
  # the app only ever publishes to this one queue (see OutboxDispatcher /
  # AzureServiceBusSubscriptionEventPublisher).
  sku = "Basic"
}

resource "azurerm_servicebus_queue" "subscription_events" {
  name         = var.service_bus_queue_name
  namespace_id = azurerm_servicebus_namespace.main.id
  # Matches the outbox pattern's own at-least-once delivery expectation (see the main README's
  # "Queues and background jobs" section) - a message is only removed once SubscriptionEventConsumer
  # explicitly completes it, never on a bare receive.
  lock_duration      = "PT1M"
  max_delivery_count = 10
}

# --- Key Vault (every secret below, never a raw App Service app setting) ---

resource "azurerm_key_vault" "main" {
  # Key Vault names have a hard 24-char ARM limit, unlike every other resource type here (63+
  # chars) - truncating base_name keeps this comfortably under that limit.
  name                       = "kv-${substr(var.base_name, 0, 8)}-${random_string.suffix.result}"
  resource_group_name        = azurerm_resource_group.main.name
  location                   = azurerm_resource_group.main.location
  tenant_id                  = data.azurerm_client_config.current.tenant_id
  sku_name                   = "standard"
  rbac_authorization_enabled = true
  soft_delete_retention_days = 7
}

# Terraform itself needs write access to create the secrets below - the "Secrets Officer" role
# (get/list/set/delete), separate from the App Service's own "Secrets User" role (get/list only)
# granted further down.
resource "azurerm_role_assignment" "deployer_secrets_officer" {
  scope                = azurerm_key_vault.main.id
  role_definition_name = "Key Vault Secrets Officer"
  principal_id         = data.azurerm_client_config.current.object_id
}

locals {
  sql_connection_string = "Server=tcp:${azurerm_mssql_server.main.fully_qualified_domain_name},1433;Initial Catalog=${azurerm_mssql_database.main.name};Persist Security Info=False;User ID=${var.sql_admin_login};Password=${var.sql_admin_password};MultipleActiveResultSets=False;Encrypt=True;TrustServerCertificate=False;Connection Timeout=30;"

  # Matches the app's own ConnectionStrings:Redis shape (host:port,password=...,ssl=True,
  # abortConnect=false), same abortConnect/timeout settings already proven live in appsettings.json.
  redis_connection_string = "${azurerm_redis_cache.main.hostname}:${azurerm_redis_cache.main.ssl_port},password=${azurerm_redis_cache.main.primary_access_key},ssl=True,abortConnect=false,connectTimeout=1000,syncTimeout=1000,connectRetry=1"

  key_vault_secrets = {
    "sql-connection-string"          = local.sql_connection_string
    "blob-storage-connection-string" = azurerm_storage_account.main.primary_connection_string
    "redis-connection-string"        = local.redis_connection_string
    "service-bus-connection-string"  = azurerm_servicebus_namespace.main.default_primary_connection_string
    "jwt-secret-key"                 = var.jwt_secret_key
    "stripe-secret-key"              = var.stripe_secret_key
    "stripe-webhook-secret"          = var.stripe_webhook_secret
  }
}

resource "azurerm_key_vault_secret" "secrets" {
  for_each     = local.key_vault_secrets
  name         = each.key
  value        = each.value
  key_vault_id = azurerm_key_vault.main.id

  depends_on = [azurerm_role_assignment.deployer_secrets_officer]
}

# --- Container Registry ---
# Found while validating this with `terraform validate` (see the main README's IaC notes): the
# azurerm provider's own azurerm_linux_web_app application_stack.dotnet_version only accepts up
# to "10.0" - Azure App Service's Linux runtime stack list doesn't yet include .NET 11 as a
# built-in, code-based deployment option, and the app's published binaries genuinely require the
# .NET 11 ASP.NET Core runtime, so pinning 10.0 would be factually wrong, not a style choice - it
# would fail to start on real Azure. A custom container - already built and CI-verified in this
# project's own Dockerfile/docker-compose/CI phases - sidesteps the gap: the exact same image that
# passes the docker-e2e CI job is what gets deployed here.
resource "azurerm_container_registry" "main" {
  name                = "${var.base_name}acr${random_string.suffix.result}" # ACR names are alphanumeric only, no hyphens
  resource_group_name = azurerm_resource_group.main.name
  location            = azurerm_resource_group.main.location
  sku                 = "Basic" # cheapest tier (10GB storage, no geo-replication) - plenty for one image
  admin_enabled       = false   # pulled via the web app's own managed identity (AcrPull role below), never an admin username/password
}

# --- App Service (API) ---

resource "azurerm_service_plan" "main" {
  name                = "${var.base_name}-plan"
  resource_group_name = azurerm_resource_group.main.name
  location            = azurerm_resource_group.main.location
  os_type             = "Linux"
  sku_name            = var.app_service_plan_sku
}

locals {
  key_vault_ref = { for name, secret in azurerm_key_vault_secret.secrets : name => "@Microsoft.KeyVault(SecretUri=${azurerm_key_vault.main.vault_uri}secrets/${name}/)" }

  common_app_settings = {
    ASPNETCORE_ENVIRONMENT                 = "Production"
    "ConnectionStrings__DefaultConnection" = local.key_vault_ref["sql-connection-string"]
    "ConnectionStrings__Redis"             = local.key_vault_ref["redis-connection-string"]
    "BlobStorage__ConnectionString"        = local.key_vault_ref["blob-storage-connection-string"]
    "ServiceBus__ConnectionString"         = local.key_vault_ref["service-bus-connection-string"]
    "Jwt__SecretKey"                       = local.key_vault_ref["jwt-secret-key"]
    "Stripe__SecretKey"                    = local.key_vault_ref["stripe-secret-key"]
    "Stripe__WebhookSecret"                = local.key_vault_ref["stripe-webhook-secret"]
    # Without this, the deployed frontend hits the exact same "No Access-Control-Allow-Origin"
    # failure documented as bug #13 in the main README, just against the real deployed origin
    # instead of localhost:4200.
    "Cors__AllowedOrigins__0" = "https://${azurerm_static_web_app.frontend.default_host_name}"
    WEBSITES_PORT             = "8080"
  }
}

resource "azurerm_linux_web_app" "api" {
  name                = "${var.base_name}-api-${random_string.suffix.result}"
  resource_group_name = azurerm_resource_group.main.name
  location            = azurerm_resource_group.main.location
  service_plan_id     = azurerm_service_plan.main.id
  https_only          = true

  identity {
    type = "SystemAssigned"
  }

  site_config {
    # See variables.tf's app_service_plan_sku doc comment - this app genuinely needs Always On
    # (Hangfire, the outbox dispatcher, the Service Bus consumer, the ticket-escalation sweep all
    # run as hosted services that stop the moment Free/Shared tiers idle-unload the app).
    always_on                               = true
    container_registry_use_managed_identity = true
    application_stack {
      docker_image_name   = "supporthub-api:${var.image_tag}"
      docker_registry_url = "https://${azurerm_container_registry.main.login_server}"
    }
  }

  app_settings = local.common_app_settings
}

resource "azurerm_linux_web_app_slot" "slots" {
  for_each       = var.additional_slot_names
  name           = each.value
  app_service_id = azurerm_linux_web_app.api.id

  identity {
    type = "SystemAssigned"
  }

  site_config {
    always_on                               = true
    container_registry_use_managed_identity = true
    application_stack {
      docker_image_name   = "supporthub-api:${var.image_tag}"
      docker_registry_url = "https://${azurerm_container_registry.main.login_server}"
    }
  }

  app_settings = merge(local.common_app_settings, { ASPNETCORE_ENVIRONMENT = "Staging" })
}

resource "azurerm_role_assignment" "web_app_acr_pull" {
  scope                = azurerm_container_registry.main.id
  role_definition_name = "AcrPull"
  principal_id         = azurerm_linux_web_app.api.identity[0].principal_id
}

resource "azurerm_role_assignment" "slot_acr_pull" {
  for_each             = azurerm_linux_web_app_slot.slots
  scope                = azurerm_container_registry.main.id
  role_definition_name = "AcrPull"
  principal_id         = each.value.identity[0].principal_id
}

resource "azurerm_role_assignment" "web_app_secrets_user" {
  scope                = azurerm_key_vault.main.id
  role_definition_name = "Key Vault Secrets User"
  principal_id         = azurerm_linux_web_app.api.identity[0].principal_id
}

resource "azurerm_role_assignment" "slot_secrets_user" {
  for_each             = azurerm_linux_web_app_slot.slots
  scope                = azurerm_key_vault.main.id
  role_definition_name = "Key Vault Secrets User"
  principal_id         = each.value.identity[0].principal_id
}

# --- Static Web App (frontend) ---

resource "azurerm_static_web_app" "frontend" {
  name                = "${var.base_name}-web-${random_string.suffix.result}"
  resource_group_name = azurerm_resource_group.main.name
  location            = var.static_web_app_location
  sku_tier            = "Free"
  sku_size            = "Free"
}
