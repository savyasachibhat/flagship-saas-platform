# Deploying SupportHub to Azure

Everything in this repo (backend, frontend, Docker images, CI/CD workflow, Bicep/Terraform IaC)
was written and verified as far as possible **without** Docker, an Azure account, or the `az`
CLI — none of those exist in the dev environment this was built in. This doc is the complete,
self-contained walkthrough for the one environment that *does* have them: your personal machine.
Read it start to finish without needing anything else from the conversation that produced it.

Each step says how to verify it actually worked before moving to the next one — don't skip the
verification; a half-finished step is the most common source of a confusing error two steps later.

## 0. Before you start

You need:
- A personal Microsoft account and an Azure subscription (Free Account or Pay-As-You-Go with a
  budget alert set — see `cloud projects/SETUP-GUIDE.md` if you don't already have one from that
  portfolio leg; the account-creation steps there apply unchanged here).
- About 45 minutes, uninterrupted.

## 1. Install the tools

```powershell
winget install Git.Git
winget install Microsoft.DotNet.SDK.11       # the API targets net11.0 - match it exactly
winget install OpenJS.NodeJS.LTS
winget install Microsoft.AzureCLI
winget install Docker.DockerDesktop
winget install Hashicorp.Terraform           # only if you're deploying with Terraform, not Bicep
```

Close and reopen your terminal after installing (PATH changes don't apply to an already-open
one), then verify every one of them:

```powershell
git --version
dotnet --version          # should start with 11.
node --version
az --version
docker --version
terraform --version
```

**Docker Desktop needs one extra step the first time**: it requires WSL2. If `docker --version`
works but `docker ps` hangs or errors, open Docker Desktop once from the Start menu — it'll walk
you through enabling WSL2 and may ask for a restart.

The Bicep CLI doesn't need a separate install — `az bicep install` pulls it the first time any
`az bicep`/`az deployment` command needs it:

```powershell
az bicep install
az bicep version
```

## 2. Clone this repo and sanity-check it runs locally

```powershell
cd C:\Users\<you>\flagships     # or wherever you keep this leg of the portfolio
git clone <your saas-platform remote URL> saas-platform
cd saas-platform
```

```powershell
cd backend\src\SupportHub.Api
dotnet restore
dotnet test ..\..\tests\SupportHub.Tests\SupportHub.Tests.csproj   # 64 tests, no external dependencies
dotnet run
```

Leave that running, open a second terminal:

```powershell
cd frontend
npm install
npm start
```

Open `http://localhost:4200`, sign up a tenant, create a customer and a ticket. If that all
works, the app itself is in good shape and anything from here on is genuinely about the *Azure*
part, not a half-broken app. Stop both (Ctrl+C in each terminal).

Then confirm the full Docker stack — the one thing this repo's own dev environment could never
verify (see the main README's "Docker" section):

```powershell
docker compose up --build
```

Visit `http://localhost:8081`, repeat the signup/customer/ticket check against the containerized
stack, then `docker compose down -v`. If this step fails, fix it before going anywhere near Azure
— a broken image is a broken image whether it's running on your laptop or in App Service.

## 3. Log in and pick Bicep or Terraform

```powershell
az login
az account show      # confirm it prints the subscription you expect
```

Either IaC tool provisions the identical set of resources (see `infra/bicep/README.md` /
`infra/terraform/README.md` for the full list and cost notes) — pick whichever you want more
practice with; this doesn't need to be decided twice.

Generate two secrets you'll need either way (confirmed working on Windows PowerShell 5.1 before
being put in this doc - `RNGCryptoServiceProvider` is obsolete-marked in newer .NET but still
functional, so this should work unchanged on pwsh 7 too, just not independently verified there):

```powershell
function New-RandomSecret([int]$Bytes) {
  $buffer = New-Object byte[] $Bytes
  (New-Object System.Security.Cryptography.RNGCryptoServiceProvider).GetBytes($buffer)
  [System.Convert]::ToBase64String($buffer)
}

$env:SQL_ADMIN_PASSWORD = New-RandomSecret 24   # base64 of 24 random bytes - satisfies Azure SQL's complexity requirement (upper/lower/digit/symbol) in practice
$env:JWT_SECRET_KEY = New-RandomSecret 48
```

(Leave `STRIPE_SECRET_KEY`/`STRIPE_WEBHOOK_SECRET` unset for now — the app runs in the same
"ready to connect, not pre-connected" degraded billing mode in Azure that it does locally, until
you create a real Stripe test-mode account and come back to set those.)

### Option A — Bicep

```powershell
az group create --name rg-supporthub --location eastus

az deployment group create `
  --resource-group rg-supporthub `
  --template-file infra/bicep/main.bicep `
  --parameters sqlAdminPassword=$env:SQL_ADMIN_PASSWORD jwtSecretKey=$env:JWT_SECRET_KEY
```

### Option B — Terraform

```powershell
cd infra/terraform
terraform init

# Provision just the registry first - the web app can't start without an image in it yet (see
# step 4), so doing everything in one apply would leave it stuck in a "pulling image" failure
# state from the very first run.
terraform apply -target=azurerm_container_registry.main `
  -var="sql_admin_password=$env:SQL_ADMIN_PASSWORD" -var="jwt_secret_key=$env:JWT_SECRET_KEY"
```

Either way, note the ACR name/login server from the output — the next step needs it:

```powershell
# Bicep
az deployment group show --resource-group rg-supporthub --name main `
  --query "properties.outputs.acrLoginServer.value" -o tsv

# Terraform
terraform output -raw acr_login_server
```

## 4. Build, push, and finish the deploy

```powershell
az acr login --name <acr name from step 3>

docker build -t <acrLoginServer>/supporthub-api:latest -f backend/src/SupportHub.Api/Dockerfile backend
docker push <acrLoginServer>/supporthub-api:latest
```

**Bicep**: the `az deployment group create` from step 3 already created the App Service pointed
at this image tag — restart it to pick up the now-available image:

```powershell
az webapp restart --name <webAppName from the deployment output> --resource-group rg-supporthub
```

**Terraform**: run the real, full apply now that the registry has an image in it:

```powershell
terraform plan -var="sql_admin_password=$env:SQL_ADMIN_PASSWORD" -var="jwt_secret_key=$env:JWT_SECRET_KEY" -out=tfplan
terraform apply tfplan
```

## 5. Verify the real deployment

```powershell
curl https://<apiUrl output>/health
```

Expect `{"status":"Healthy"}` or `"Degraded"` (Degraded, with `stripe-configuration` listed, is
expected and correct if you left the Stripe keys unset — same honest distinction this project
makes everywhere else). A `503`/connection failure means the container isn't running yet; check
`az webapp log tail --name <webAppName> --resource-group rg-supporthub` for why.

**The frontend isn't deployed by the IaC above** — `skipGithubActionWorkflowGeneration` is
deliberately set on the Static Web App resource, exactly so GitHub Actions does that deploy
instead (see `.github/workflows/ci-cd.yml`'s `deploy-staging` job). Finish wiring that up:

1. `az staticwebapp secrets list --name <staticWebAppName> --resource-group rg-supporthub` — the
   `apiKey` field is your `AZURE_STATIC_WEB_APPS_API_TOKEN`.
2. Follow `.github/workflows/README.md`'s "One-time OIDC setup" section to register a federated
   credential for this repo (no publish profile, no long-lived secret).
3. Set the repository secrets/variables that section documents
   (`AZURE_CLIENT_ID`/`AZURE_TENANT_ID`/`AZURE_SUBSCRIPTION_ID`/
   `AZURE_STATIC_WEB_APPS_API_TOKEN`, `AZURE_WEBAPP_NAME`/`AZURE_RESOURCE_GROUP`).
4. Push to `main` — the `docker-e2e` job runs for real for the first time (this is the entire
   reason it was written against GitHub's Docker-equipped runners instead of this dev
   environment), then `deploy-staging` ships the frontend, then promote whenever you've reviewed
   the `production` environment's required-reviewer gate.

Once both pieces are live, repeat the step-2 smoke check (signup → customer → ticket) against the
real `https://<frontendUrl>` — this closes the one gap every "verified live vs. not" table in this
repo has been honest about: a real deployed origin actually talking to its own real deployed
backend, not `localhost` on either side.

## 6. Tear down when you're done demoing

Every resource here bills something, even at its cheapest tier (see each IaC README's cost notes).

```powershell
az group delete --name rg-supporthub --yes --no-wait     # Bicep
# or
cd infra/terraform
terraform destroy -var="sql_admin_password=$env:SQL_ADMIN_PASSWORD" -var="jwt_secret_key=$env:JWT_SECRET_KEY"   # Terraform
```

Don't delete `rg-supporthub` if you provisioned it with Terraform and then also ran a Bicep
deployment into the same group, or vice versa — pick one tool per live deployment, same as this
repo's own "IaC done twice, deliberately, never simultaneously against the same resources"
convention.

## If something's blocked

A personal laptop shouldn't hit the installer blocks this project's own dev environment did — if
`winget install` genuinely fails (not "already installed," an actual permission error), check
Windows Security's "Protection history" for a quarantined download before assuming the tool itself
is broken. If `az`/`docker`/`terraform` behave differently than this doc describes, that's worth
flagging rather than silently working around with a weaker substitute — same rule as everywhere
else in this portfolio.
