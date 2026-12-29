# Terraform infra

The same infrastructure as `../bicep`, rewritten in Terraform - done second, deliberately, once
the Bicep version's concepts were solid, same reasoning this portfolio's own `cloud projects/
01-report-jobs` already documents for picking Bicep first.

## One real, deliberate difference from the Bicep version

Bicep's `main.bicep` assumes the resource group already exists (`az group create` runs first,
then Bicep deploys into it). This Terraform config creates the resource group itself
(`azurerm_resource_group.main`), the more typical Terraform pattern - Terraform is usually given
the whole lifecycle to own, start to finish, rather than being pointed at a pre-existing scope.

## Status: `init` and `validate` both pass, never actually applied

**Verified** (no Azure account needed for either):
- `terraform init` - downloaded the `azurerm` (4.81.0) and `random` (3.9.1) providers
  successfully, produced `.terraform.lock.hcl` (committed - pins exact provider versions, same
  idea as a `package-lock.json`).
- `terraform validate` - confirms the configuration is syntactically correct, internally
  consistent, and schema-valid against the real provider. **This is what actually found a real
  deployment blocker**, not a style nitpick: `azurerm_linux_web_app`'s `application_stack
  .dotnet_version` only accepts values up to `"10.0"` in this provider version - Azure App
  Service's Linux runtime stack list doesn't yet include .NET 11 as a built-in, code-based
  deployment option. Bicep's equivalent `linuxFxVersion` is a free-form string, so
  `'DOTNETCORE|11.0'` had compiled there with zero complaint, even though it would have failed to
  actually start the app on real Azure (the published binaries genuinely require the .NET 11
  runtime - pinning `10.0` would have been factually wrong, not a style choice). Fixed in both
  tools by deploying the API as a **container** instead (`azurerm_container_registry` +
  `docker_image_name`/`docker_registry_url` here, `acr.bicep` + `linuxFxVersion:
  'DOCKER|...'` there) - the exact same image already built and CI-verified in `backend/src/
  SupportHub.Api/Dockerfile` and `.github/workflows/ci-cd.yml`'s `docker-e2e` job, not a new,
  separately-maintained artifact.
- `terraform fmt -check` - clean, canonical formatting.

**Not verified**: `terraform plan`/`terraform apply` need real Azure credentials to actually
query/create anything, which don't exist in this dev environment (no `az` CLI, no Azure account).
Same caveat as the Bicep version - `validate` catches syntax and schema mistakes, not "Azure
actually rejects this specific combination of settings" mistakes that only `plan`/`apply` against
a real subscription would surface.

## How to deploy (once the Azure account exists and `az`/`terraform` are installed)

```powershell
az login   # terraform's azurerm provider picks up this session automatically

cd infra/terraform
terraform init
terraform apply -target=azurerm_container_registry.main `
  -var="sql_admin_password=$env:SQL_ADMIN_PASSWORD" -var="jwt_secret_key=$env:JWT_SECRET_KEY"

az acr login --name <acr name from the output above>
docker build -t <acrLoginServer>/supporthub-api:latest -f ../../backend/src/SupportHub.Api/Dockerfile ../../backend
docker push <acrLoginServer>/supporthub-api:latest

terraform plan -var="sql_admin_password=$env:SQL_ADMIN_PASSWORD" -var="jwt_secret_key=$env:JWT_SECRET_KEY" -out=tfplan
terraform apply tfplan
```

(Same chicken-and-egg note as the Bicep README: the registry has to exist, and an image has to be
pushed to it, before the web app can actually start - hence provisioning the registry first with
`-target`, rather than one single `apply` for everything.)

To tear down (do this whenever not actively demoing - every resource here bills, even at its
cheapest tier):

```powershell
terraform destroy -var="sql_admin_password=$env:SQL_ADMIN_PASSWORD" -var="jwt_secret_key=$env:JWT_SECRET_KEY"
```

`terraform destroy` is the one genuine advantage Terraform has over the Bicep workflow here:
Bicep/ARM don't track a deployed resource list the same way, so tearing down means either deleting
the resource group directly (`az group delete`, which this portfolio does regardless) or writing a
separate script. Terraform always knows exactly what it created and can remove precisely that.

## Cost notes

Identical resources to the Bicep version - see `../bicep/README.md`'s cost notes, they apply here
unchanged.
