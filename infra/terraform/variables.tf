variable "base_name" {
  description = "Short, lowercase base name used for every resource below."
  type        = string
  default     = "supporthub"
}

variable "location" {
  description = "Region for most resources."
  type        = string
  default     = "eastus"
}

variable "static_web_app_location" {
  description = "Static Web Apps are only available in a handful of regions - deliberately separate from var.location."
  type        = string
  default     = "centralus"
}

variable "sql_admin_login" {
  description = "SQL admin login name."
  type        = string
  default     = "supporthubadmin"
}

variable "sql_admin_password" {
  description = "SQL admin password - always pass via TF_VAR_sql_admin_password or -var, never committed, never given a default."
  type        = string
  sensitive   = true
}

variable "jwt_secret_key" {
  description = "Signing key for this app's own JWT access/refresh tokens (Jwt:SecretKey) - 32+ chars, pass via TF_VAR_jwt_secret_key, never committed, never given a default. Stored in Key Vault, never a raw App Service app setting."
  type        = string
  sensitive   = true
}

variable "stripe_secret_key" {
  description = "Stripe secret key (Stripe:SecretKey) - leave blank to deploy with billing in the same \"ready to connect, not pre-connected\" degraded mode this project runs in locally."
  type        = string
  sensitive   = true
  default     = ""
}

variable "stripe_webhook_secret" {
  description = "Stripe webhook signing secret (Stripe:WebhookSecret) - same \"ready to connect\" default as stripe_secret_key."
  type        = string
  sensitive   = true
  default     = ""
}

variable "app_service_plan_sku" {
  description = "B1 is the minimum tier that supports Always On, which this app genuinely needs - it runs Hangfire, an outbox dispatcher, a Service Bus consumer, and a ticket-escalation sweep as hosted services, all of which stop running the moment Free/Shared tiers idle-unload the app after inactivity. A real functional requirement, not just a cost choice."
  type        = string
  default     = "B1"
}

variable "additional_slot_names" {
  description = "Extra deployment slots beyond production - \"staging\" matches .github/workflows/ci-cd.yml's deploy-staging job."
  type        = set(string)
  default     = ["staging"]
}

variable "image_tag" {
  description = "Container image tag to deploy - .github/workflows/ci-cd.yml pushes a new tag per build; defaults to \"latest\" for a manual first deploy."
  type        = string
  default     = "latest"
}

variable "service_bus_queue_name" {
  description = "Matches the app's own ServiceBusOptions.QueueName default (appsettings.json's ServiceBus:QueueName)."
  type        = string
  default     = "supporthub-subscription-events"
}
