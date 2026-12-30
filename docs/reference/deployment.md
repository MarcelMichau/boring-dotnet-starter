# Azure deployment

Review the [setup scripts](scripts.md) before the first deployment. The [environment profile](../concepts/azure.md) determines sizing and network access.

## Identity & access

- One **user-assigned managed identity per compute resource** (api, worker, each job), created by the AppHost.
- Explicit least-privilege role assignments (`WithRoleAssignments`): API gets SQL + App Configuration Data Reader + Monitoring Metrics Publisher; Worker additionally gets Service Bus Data Sender/Receiver and **Durable Task Data Contributor** on its task hub (it starts and runs orchestrations; the *Durable Task Worker* role can't schedule them, [ADR 0022](../adr/0022-run-workflows-on-durable-task-scheduler.md)). Every job identity gets Monitoring Metrics Publisher. Declared jobs (all but `smoke-test`) also get App Configuration Data Reader, plus Service Bus Data Sender/Receiver or a database role only when their `JobAccess` asks (`dlq-replay`: Service Bus, no database). `smoke-test` gets nothing else: it calls the API over HTTP. Service Bus roles are assigned on the namespace. The API has no Service Bus role. API, Worker and individual module jobs receive Key Vault Secrets User only when a declared external service needs it. The migration job has no App Configuration access.
- People who toggle flags or change runtime settings get **App Configuration Data Owner** on the store (dev: the team; prod: a small ops group). Access keys are disabled on both stores.
- SQL: Entra authentication only (SQL auth disabled). The MigrationService's identity is the server's Entra administrator, and it gives every other identity one database role ([ADR 0033](../adr/0033-make-the-migrations-identity-the-sql-administrator.md)); audit tables insert-only for app identities (see [Audit](../concepts/audit.md)).
- Container registry: admin user off, pulls via managed identity.
- **Container images**: built by the .NET SDK's container publishing under `aspire deploy`, with no Dockerfiles. Hosts set `ContainerFamily` to `resolute-chiseled-extra` for the .NET 11 images on Ubuntu 26.04. Chiseled images omit the shell and package manager. The `-extra` variant keeps ICU and time zone data for SqlClient and `TimeProvider`/`DateTimeOffset` work. Images run as the SDK's default non-root `app` user. Aspire's container build honours the property, and the apps, jobs and probes work on the chiseled image. [Microsoft's .NET 11 ASP.NET image tags](https://github.com/dotnet/dotnet-docker/blob/main/README.aspnet.md#full-tag-listing)
- **Deploying identity** — a **user-assigned managed identity per environment**, created by `scripts/bootstrap.cs`, with an OIDC **federated credential** that trusts the CI system's issuer (GitHub Actions unless `--oidc-issuer` names another) and matches its exact subject:
  - New GitHub.com repositories use `repo:<owner>@<owner-id>/<repo>@<repo-id>:environment:<env>`. Older repositories can still use the name-only subject, and repositories can customize their claims. Resolve or accept the exact subject before creating the credential. [GitHub OIDC reference](https://docs.github.com/en/actions/reference/security/oidc#immutable-subject-claims)
  - Azure RBAC on its own resource group only: **Contributor** + **Role Based Access Control Administrator**, conditioned to assigning only the roles the AppHost grants (not unconstrained User Access Administrator). The role list comes from `aspire publish` output; the deploy workflow fails early, naming the missing role, when the AppHost grants a role outside the condition.
  - Microsoft Graph: `Application.ReadWrite.OwnedBy` app role (admin consent once per tenant).
  - No app registration and no secret for the deployer itself.

## CI/CD (GitHub Actions)

```text
ci.yml       (pull_request, push to main)
  see [Testing](../concepts/testing.md): fast tests (incl. building scripts), integration, system, infra (aspire publish + PSRule)

codeql.yml   (pull_request, push to main, weekly)

deploy.yml   (push to main, manual) → deploy-environment.yml, once per environment
  deploy-dev  ── GitHub Environment "dev"
     azure/login (OIDC → dev deploy identity)
     aspire deploy --environment dev --non-interactive   (runs the migrations and the smoke test; one retry after a short wait on failure)
  deploy-prod ── GitHub Environment "prod", required reviewers (manual approval)
     same steps with --environment prod
```

- **No Azure secrets in GitHub**: OIDC workload identity federation; `AZURE_CLIENT_ID` / `AZURE_TENANT_ID` are plain variables set by the bootstrap script.
- **All deploy inputs come from GitHub Environment variables**: `Azure__SubscriptionId`, `Azure__Location`, `Azure__ResourceGroup`, `Azure__TenantId`, `Parameters__*`. The deploy workflow passes every `Parameters__*` variable the environment has (and only those it has, so an unset one keeps the AppHost's default rather than becoming an empty string). The `Parameters__snake_case` settings are plain configuration that `EnvironmentProfile` reads (GitHub variable names allow only letters, digits and underscores). A new Aspire parameter (`AddParameter`) needs a name of letters, digits and hyphens; read a `Parameters:snake_case` setting into it with `AddParameterFromConfiguration("kebab-name", "Parameters:snake_case")`, as `dev-allowed-ips` does.
- **One retry of `aspire deploy`**: Entra's replication lag can fail the first creation of an app registration's service principal. Every resource is idempotent, so the job waits briefly and runs `aspire deploy` once more before failing ([ADR 0013](../adr/0013-register-entra-applications-as-bicep.md)).
- **Deployment state cache is NOT used in CI** (it stores prompted values, possibly secrets, in plain text). Never pass `--clear-cache` in CI (known issue: it cancels in non-interactive mode).
- **A local `aspire deploy` does save state**, in `~/.aspire/deployments/<AppHost hash>/<env>.json` with a `.migration` sidecar. Later deploys from that machine reuse it and skip provisioning steps it records as done. `scripts/teardown.cs` deletes the environment's state on the machine that runs it ([tear down an environment](../guides/tear-down.md)).
- **Rebuild per environment from the same commit**; reproducibility from `global.json`, Central Package Management and NuGet lock files.
- **Smoke test runs inside the environment** after each deploy (and every 5 minutes): `/health/ready` + protected endpoint returns 401 without a token. GitHub-hosted runners can't reach the internal prod API.
  - One scheduled `smoke-test` job ([ADR 0025](../adr/0025-run-smoke-tests-as-one-scheduled-job.md)): `aspire deploy` starts it in a `run-smoke-test` pipeline step once the API and Worker have rolled out, and fails if it does. The new revisions are already serving by then. In CI a failure also triggers the one retry of `aspire deploy` ([ADR 0034](../adr/0034-run-the-smoke-test-as-a-pipeline-step.md)).
  - It calls the API at `http://<api>`, the in-environment app name, set by the AppHost in Azure. Dev's ingress IP allow list blocks the environment FQDN even from inside the environment; app-name calls skip it, so the allow list stays exactly the developers' addresses.
  - The protected path is the Worker setting `Smoke:ProtectedPath` (one of a module's GET endpoints). With no module there is no protected endpoint, and the 401 check is skipped with a warning.
  - Cost: every 5 minutes keeps one dev API replica warm, though dev's API minimum is 0.

## Database migrations in Azure

- Migrations must be backward compatible (expand → deploy → contract).
- The MigrationService runs as a manual-trigger Container Apps Job and must finish before new API/Worker revisions go live ([ADR 0014](../adr/0014-run-migrations-as-a-job-before-rollout.md)):
  - `aspire deploy` deploys a manual job but never runs it, and `WaitForCompletion` only orders local `aspire run`. The AppHost keeps `WaitForCompletion(migrations)` for local runs.
  - A custom pipeline step, `run-migrations` (`builder.Pipeline.AddStep`), depends on `provision-<migrations>-containerapp` and is required by every `provision-<api|worker>-containerapp`. It starts a job execution through ARM (`Azure.ResourceManager.AppContainers`), polls it, and throws unless it ends `Succeeded`. The deploy, and with it the rollout, stops, and the previous revisions keep serving.
  - The job sets `ReplicaRetryLimit = 0`, so a bad migration isn't retried blindly, and an explicit `ReplicaTimeout`.
  - The step uses the same credential source Aspire uses for provisioning, so CI and a local `aspire deploy` behave the same.
  - A failed deploy still updates the job definition to the new image. The next successful deploy overwrites it, and the job is manual, so nothing runs it by accident.
  - `aspire deploy --list-steps` reports the step's dependency as unknown, because per-resource compute steps only exist once a deploy starts. A real deploy resolves it.
