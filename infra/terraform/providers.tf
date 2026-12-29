terraform {
  required_version = ">= 1.9"

  required_providers {
    azurerm = {
      source  = "hashicorp/azurerm"
      version = "~> 4.0"
    }
    random = {
      source  = "hashicorp/random"
      version = "~> 3.6"
    }
  }
}

provider "azurerm" {
  features {
    key_vault {
      # Portfolio demo, not production - a real production setup would leave the default
      # (soft-delete + purge protection) and plan around the 7/90-day recovery window instead.
      purge_soft_delete_on_destroy = true
    }
  }
}

data "azurerm_client_config" "current" {}
