# Bicep infra

Provisions everything the API + frontend need: an App Service Plan + Linux Web App (API, deployed
as a container - see "A real finding" below) with a `staging` deployment slot, a Static Web App
(Angular frontend), an Azure SQL Server + Database (serverless, free-offer-eligible), a Storage
Account + Blob container (ticket attachments), Azure Cache for Redis, an Azure Service Bus
namespace + queue, an Azure Container Registry, and a Key Vault holding every secret these need -
from day one, not retrofitted later, unlike this portfolio's own earlier `cloud projects/
01-report-jobs`, where Key Vault was a later milestone and secrets started out as plain app
settings.

## Status: compiles cleanly, never actually deployed

**Verified**: `bicep build main.bicep` compiles with zero errors or warnings (confirmed with the
standalone `bicep.exe` CLI, the same installer-bypass trick already used elsewhere in this
portfolio). This means the syntax, types, and resource schema references are all valid.

**Not verified**: nothing here has ever been deployed against a real Azure subscription - no `az`
CLI and no Azure account exist in this dev environment. `bicep build` catches syntax/schema
mistakes, not logic mistakes that only show up at deploy time (a SKU combination Azure actually
rejects, a region that doesn't support one of these resource types). Treat this as a strong first
draft, not a guarantee - the first real `az deployment group create` is likely to surface at least
one thing that needs a small fix. See `docs/DEPLOY.md` at the repo root for the full deploy
walkthrough once that's possible (a personal machine with `az` CLI installed).

## A real finding, not a hypothetical caveat

Validating the Terraform rewrite of this same infrastructure (`../terraform`) with `terraform
validate` surfaced something Bicep's own, more permissive validation let slip through silently:
the Azure App Service Linux runtime stack list does not yet include .NET 11 as a built-in,
code-based deployment option (Terraform's provider schema enforces an enum that tops out at
`10.0`; Bicep's `linuxFxVersion` is just a free-form string, so `'DOTNETCORE|11.0'` compiles fine
even though it would fail to actually start the app on real Azure - this app's published binaries
genuinely require the .NET 11 ASP.NET Core runtime). Both `main.bicep` and `../terraform/main.tf`
deploy the API as a **container** instead - the exact same image already built and CI-verified in
`backend/src/SupportHub.Api/Dockerfile` and `.github/workflows/ci-cd.yml`'s `docker-e2e` job, not
a new, separately-maintained artifact. `modules/acr.bicep` provisions the registry the container
is pulled from, via the web app's own managed identity (`AcrPull` role), never an admin
username/password.

## How to deploy (once the Azure account exists and `az` CLI is installed)

```powershell
az acr login --name <acrName>   # after the first deployment below produces an ACR
docker build -t <acrLoginServer>/supporthub-api:latest -f backend/src/SupportHub.Api/Dockerfile backend
docker push <acrLoginServer>/supporthub-api:latest

az group create --name rg-supporthub --location eastus

az deployment group create `
  --resource-group rg-supporthub `
  --template-file main.bicep `
  --parameters sqlAdminPassword=$env:SQL_ADMIN_PASSWORD `
               jwtSecretKey=$env:JWT_SECRET_KEY
```

(Chicken-and-egg note: the registry doesn't exist until the first deployment creates it, so the
very first `az deployment group create` runs with no image pushed yet - the App Service will sit
in a "pulling image" failure state until the `docker build`/`push` above happens once, then it'll
start normally. Every deployment after the first has the registry ready in advance.)

Useful to run **before** the real deploy, to catch logic mistakes without actually creating
anything:

```powershell
az deployment group what-if --resource-group rg-supporthub --template-file main.bicep --parameters sqlAdminPassword=... jwtSecretKey=...
```

## Cost notes

- App Service Plan: `B1` by default - **not** Free/Shared, deliberately (see `modules/
  appService.bicep`'s own doc comment: this app runs Hangfire, an outbox dispatcher, a Service Bus
  consumer, and a ticket-escalation sweep as hosted services, all of which need Always On, which
  Free/Shared tiers don't support at all).
- SQL Database: serverless `GP_S_Gen5`, auto-pauses after 60 minutes idle - the SKU Azure's SQL
  free offer applies to (100,000 vCore-seconds + 32GB/month, one database per subscription).
- Redis: Basic C0 - the cheapest tier that exists (250MB, no SLA, no replication).
- Service Bus: Basic namespace - cheapest tier, queues only (no topics), which is all this app
  uses.
- Container Registry: Basic SKU - 10GB storage, no geo-replication; one image easily fits.
- Storage Account: `Standard_LRS` - cheapest replication tier.
- Static Web App: `Free` tier - 100GB bandwidth/month.
- Key Vault: `standard` SKU - billed per operation, effectively free at this project's volume.

None of this is "free no matter what" - it's "free or near-free at the usage levels a portfolio
demo will ever hit." B1 and the Basic tiers above are the main ongoing costs; tear down the
resource group (`az group delete --name rg-supporthub`) whenever not actively demoing.

## Known gaps, intentional for now

- `sql.bicep`'s firewall rule allows any Azure-hosted resource (`0.0.0.0-0.0.0.0`, Azure's
  documented "allow Azure services" special case) - fine for a demo, not how a real production
  setup would restrict database access (a VNet or private endpoint would be the real answer, out
  of scope here).
- No custom domain / SSL cert setup - the default `*.azurewebsites.net` /
  `*.azurestaticapps.net` URLs are enough for a portfolio demo.
- Google/GitHub/OIDC SSO client IDs/secrets (`ExternalAuth:*`) are not wired into Key Vault or app
  settings here - this project's SSO stays in its already-documented "ready to connect, not
  pre-connected" degraded mode even once deployed, same as locally, unless those are added later.
