output "api_url" {
  value = "https://${azurerm_linux_web_app.api.default_hostname}"
}

output "frontend_url" {
  value = "https://${azurerm_static_web_app.frontend.default_host_name}"
}

output "sql_server_fqdn" {
  value = azurerm_mssql_server.main.fully_qualified_domain_name
}

output "storage_account_name" {
  value = azurerm_storage_account.main.name
}

output "key_vault_name" {
  value = azurerm_key_vault.main.name
}

output "redis_name" {
  value = azurerm_redis_cache.main.name
}

output "service_bus_namespace_name" {
  value = azurerm_servicebus_namespace.main.name
}

output "acr_login_server" {
  value = azurerm_container_registry.main.login_server
}
