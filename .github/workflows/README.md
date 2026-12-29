# CI/CD pipeline

`ci-cd.yml` runs on every push/PR to `main`. Status, honestly: the `backend-test`,
`frontend-test`, and `docker-e2e` jobs are real and will run as soon as this is pushed to GitHub —
GitHub-hosted runners have Docker preinstalled, which this project's own local dev environment
does not, so `docker-e2e` is the *first* place `docker-compose.yml` and both Dockerfiles actually
get built and run, not just written (see the main README's "Docker" section for what was and
wasn't possible to verify locally). The `deploy-staging`/`promote-to-production` jobs are written
against this portfolio's established convention (see `cloud projects/01-report-jobs`) but **cannot
run yet** — no Azure resources exist for this project until the IaC phase provisions them.

## Jobs

1. **`backend-test`** — restore/format-check/build/test the .NET solution, publish the API,
   upload it as the `api-publish` artifact.
2. **`frontend-test`** — `npm ci`, Vitest unit tests, a `production`-configuration build, upload
   the output as the `frontend-dist` artifact.
3. **`docker-e2e`** — builds both Docker images, brings up the full `docker-compose.yml` stack,
   waits for `/health`, confirms the frontend responds, then runs the real `e2e/` Playwright suite
   against the containerized stack (not against `ng serve`/`dotnet run` — a genuinely different
   code path, since nginx is doing the reverse-proxying here, not the dev server). Scans both
   images with Trivy (report-only, `exit-code: 0` — this is a portfolio project, not a gated
   production pipeline). Always tears the stack down, win or lose.
4. **`deploy-staging`** (needs 1–3, `main` pushes only, `environment: staging`) — Azure OIDC
   login, deploys the API to an App Service staging slot and the frontend to a Static Web App.
5. **`promote-to-production`** (needs 4, `environment: production`) — swaps the staging slot into
   production. The manual approval gate is a **required reviewer configured on the `production`
   GitHub Environment itself** (Settings → Environments → production → required reviewers) — there
   is nothing in the YAML that pauses it otherwise.

## Required secrets (repository or environment-scoped)

| Secret | Used by | Where it comes from |
|---|---|---|
| `AZURE_CLIENT_ID` / `AZURE_TENANT_ID` / `AZURE_SUBSCRIPTION_ID` | `azure/login@v2` (OIDC — no password/secret, no publish profile) | A Microsoft Entra ID app registration with a federated credential trusting this repo, same as `01-report-jobs` |
| `AZURE_STATIC_WEB_APPS_API_TOKEN` | Static Web Apps deploy | `az staticwebapp secrets list` (or the IaC's own output) once the Static Web App resource exists |

## Required variables (repository or environment-scoped)

| Variable | Used by |
|---|---|
| `AZURE_WEBAPP_NAME` | Both the App Service deploy step and the slot-swap step |
| `AZURE_RESOURCE_GROUP` | The slot-swap step |

## One-time OIDC setup (run once the Azure resources exist)

```bash
az ad app create --display-name supporthub-github-actions
appId=$(az ad app list --display-name supporthub-github-actions --query "[0].appId" -o tsv)
az ad sp create --id "$appId"

az ad app federated-credential create --id "$appId" --parameters '{
  "name": "supporthub-main-branch",
  "issuer": "https://token.actions.githubusercontent.com",
  "subject": "repo:<your-org>/<your-repo>:ref:refs/heads/main",
  "audiences": ["api://AzureADTokenExchange"]
}'

az role assignment create --assignee "$appId" --role Contributor \
  --scope "/subscriptions/<subscription-id>/resourceGroups/<resource-group>"
```

Then set `AZURE_CLIENT_ID`=`$appId`, `AZURE_TENANT_ID`=your tenant id, `AZURE_SUBSCRIPTION_ID`=
your subscription id as repository secrets. This is the exact same federated-credential pattern
`01-report-jobs` already documents and uses — no publish profiles, no long-lived client secrets.
