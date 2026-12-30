# Starter

A modular-monolith API and Worker on .NET 11, run locally with Aspire and deployed to Azure Container Apps.

## Prerequisites

- .NET 11 SDK (the version in `global.json`)
- An Aspire container runtime for SQL and Service Bus. On Windows, [WSLc](https://aspire.dev/get-started/prerequisites/)
  works alongside the Docker and Podman options. Check `aspire doctor` and select WSLc explicitly with
  `$env:ASPIRE_CONTAINER_RUNTIME = 'wslc'` in PowerShell if necessary. Inside WSL use a Linux runtime such as Docker Engine.
- For Azure: the Azure CLI (`az login`)
<!--#if (ci == "github") -->
- For GitHub setup: the GitHub CLI (`gh auth login`)
<!--#endif -->

The repository pins its .NET tools in `.config/dotnet-tools.json`. Restore them once per clone:

```
dotnet tool restore
```

`dotnet aspire` and `dotnet ef` then run the pinned versions. A workstation-wide Aspire CLI works too, as `aspire`. If
the first restore on a machine reports that a command "is not contained in the package", run it again
([dotnet/sdk#53783](https://github.com/dotnet/sdk/issues/53783)), or use `dotnet scripts/restore-tools.cs`, which
retries once on that error. CI uses the script.

## Run locally

Mint a development token before first startup to create the signing key. If a running API reports a missing
signature key after your first mint, restart the API once.
<!--#if (!sampleModule) -->
This project starts without modules. The placeholder scope `Example.Read` initializes the signing key
and grants no permissions here. After adding a module, mint a new token with its declared scopes.
<!--#endif -->

```
<!--#if (sampleModule) -->
dotnet scripts/dev-token.cs -- --scope Orders.Read --scope Orders.Write
<!--#else -->
dotnet scripts/dev-token.cs -- --scope Example.Read
<!--#endif -->
dotnet aspire run
```

If trust appears stuck, check the Windows desktop for a prompt, even when launching from WSL. Run
`dotnet dev-certs https --trust` interactively and verify with `dotnet dev-certs https --check --trust`.
For Linux OpenSSL clients that still reject local HTTPS, [append the development trust directory](https://aspire.dev/app-host/certificate-configuration/)
and restart the affected process. Adjust the default system directory for your distribution.

```sh
export SSL_CERT_DIR="${SSL_CERT_DIR:-/usr/lib/ssl/certs}:$HOME/.aspnet/dev-certs/trust"
```

The AppHost starts the Azure SQL Database container and the Service Bus emulator, applies the migrations (`migrations`), then starts
the API and the Worker. The Aspire dashboard shows logs, traces and metrics. Select **Scalar** on the `api` resource to open the API explorer.
<!--#if (workflows) -->
The Worker hosts the Durable Task workflows; locally they run on the Durable Task Scheduler emulator, whose dashboard
the `workflows` resource links.
<!--#endif -->

The jobs are resources you start from the dashboard: `housekeeping`, `audit-retention`, `audit-erase`, `dlq-replay`,
`smoke-test` and each module's jobs. In Azure each is a Container Apps Job, on a schedule or started by hand
(`docs/runbooks.md`).

Every API endpoint needs a token. Locally the API trusts development tokens from `scripts/dev-token.cs`: scopes for a
user caller, app roles (a permission plus `.All`) for a service caller, as Entra issues them:

```
<!--#if (sampleModule) -->
dotnet scripts/dev-token.cs -- --scope Orders.Read --scope Orders.Write
dotnet scripts/dev-token.cs -- --role Orders.Read.All --name billing-service
<!--#else -->
dotnet scripts/dev-token.cs -- --scope <Module>.Read --scope <Module>.Write
dotnet scripts/dev-token.cs -- --role <Module>.Read.All --name another-service
<!--#endif -->
```

The token is printed on its own line; send it as `Authorization: Bearer <token>`.

<!--#if (sampleModule) -->
Some endpoints also need a user role for user callers, such as `Orders.Auditor` for the audit trail
(`.RequirePermission(OrdersPermissions.AuditRead, OrdersRoles.Auditor)`): admin consent hands a scope to every user in
<!--#else -->
Some endpoints also need a user role for user callers, such as each module's `<Module>.Auditor` for its audit trail
(`.RequirePermission(<Module>Permissions.AuditRead, <Module>Roles.Auditor)`): admin consent hands a scope to every user in
<!--#endif -->
the tenant, so the scope alone doesn't limit who reads it. Services still need only the app role, unless the endpoint
is for users only (`RequirePermission(permission, delegatedOnly: true)`), which refuses services whatever their roles.
`--claim` adds other claims a feature reads, such as a profile:

```
<!--#if (sampleModule) -->
dotnet scripts/dev-token.cs -- --scope Orders.Audit.Read --user-role Orders.Auditor --claim email=dev@example.com
<!--#else -->
dotnet scripts/dev-token.cs -- --scope <Module>.Audit.Read --user-role <Module>.Auditor --claim email=dev@example.com
<!--#endif -->
```

To accept tokens from a second issuer as well, such as customers from an External ID tenant, add its scheme in the
callback `ApiHost.cs` can pass to `AddApiPlatform`: a JwtBearer scheme for the issuer, and a policy scheme that forwards
each request by the token's issuer and becomes the default (`AuthenticationOptions.DefaultScheme`). `RequirePermission`
works unchanged. `Api:Docs:OAuth:Authority` points the docs sign-in at that tenant if its users try the API there.

## Tests

```
dotnet test
```

Unit, architecture and contract tests need nothing else. Integration and system tests start containers through Aspire,
so they need an Aspire container runtime. Each integration assembly owns a SQL container. On a constrained
machine try `dotnet test --max-parallel-test-modules 2` to limit concurrent starts.

`dotnet build` writes the API's OpenAPI document to `openapi/v1.json`. Commit it with the API change, so review sees it.
With `CI=true` the build leaves the file alone, and the contract tests fail if it doesn't match the API. If your CI
system doesn't set that variable, set it yourself: it also makes restore check the lock files.

The contract tests also compare each integration event's JSON Schema with `contracts/<subject>.schema.json`. When an
event change is intended, update the snapshots and commit them too:

```
UPDATE_SNAPSHOTS=1 dotnet test --project tests/Starter.ContractTests
```

A breaking change to a published event (a removed or retyped property, a newly required one) fails even then: publish
a new version of the event instead (`OrderPlacedV2`).

## Code quality

NuGet audits direct and transitive dependencies when you restore the solution or build a file-based script.
Low, moderate, high and critical advisories (`NU1901`–`NU1904`) fail restore and any build that runs it.
Use `dotnet nuget why Starter.slnx <PackageId>` to find which dependency brings in a vulnerable package, then update
the package or the dependency that brings it in and commit the refreshed lock files.
See [NuGet package auditing](https://learn.microsoft.com/en-us/nuget/concepts/auditing-packages).

With the .NET 10 runtime installed alongside the .NET 11 SDK, run ReSharper InspectCode from the solution directory. Open `artifacts/inspectcode.html` to review the findings by file and inspection.

```sh
dotnet tool restore
dotnet restore Starter.slnx
dotnet jb inspectcode Starter.slnx --no-build --format=Html --output=artifacts/inspectcode.html
```

## Add a module

The repository carries its own module template, `boring-module`, with this solution's names already in it. Install it
once per machine, then run it from the repository root:

```
dotnet new install ./templates/module
dotnet new boring-module -n Billing --allow-scripts yes
```

It creates `src/Modules/Billing/` (the module and its `.Contracts` project) and `tests/Modules/Billing/` (unit and
integration tests). The module starts with:

- the `billing` schema with outbox, inbox and audit tables, and its initial migration;
- the topic `billing`, with no subscriptions yet;
- the permissions `Billing.Read`, `Billing.Write` and `Billing.Audit.Read`;
- `GET /v1/billing/audit`;
- an options class with its validator.

`--with-example` adds one feature end to end: an aggregate, create and get endpoints, their migration and tests.

Use a disposable module for learning and generate the real module without the example. If you keep the module,
never delete a migration file by hand. For a **latest, unshipped, never applied** example, while the project
still builds, run the [EF 11 removal command](https://learn.microsoft.com/ef/core/cli/dotnet) from the repository root.

```
dotnet ef migrations remove --offline -p src/Modules/Billing/Starter.Billing -c BillingDbContext
```

Inspect the reverted snapshot, remove the item mapping, domain, handlers, routes and tests, then scaffold the
replacement and inspect its SQL. Keep the original `.boring-module.json`. If files were deleted, restore the matching
migration, designer and snapshot first. Unwind disposable additions newest first. If already applied locally, roll
the disposable database back or recreate it first. Keep shared or shipped migrations and retire features with a
reviewed follow-up migration that preserves needed data. Avoid blind `--force` removal, which can roll back a database.

The template adds four projects to the solution, references the module from the catalog and restores packages.
Add the line it prints to `ModuleCatalog.All` in `src/Modules/Starter.Modules/ModuleCatalog.cs`.

The catalog is the one list of modules: the API, the Worker, the MigrationService and the AppHost loop over it. The
architecture tests fail, naming the missing line, until the module is listed. Then build, and commit the new projects
with the updated `openapi/v1.json` and the hosts' and tests' updated `packages.lock.json` files: CI restores in locked
mode.

`dotnet ef` runs through the MigrationService (`.config/dotnet-ef.json`), so it finds a module's context once the module
is in the catalog. To change the schema:

```
dotnet ef migrations add <Name> -p src/Modules/Billing/Starter.Billing -c BillingDbContext
```

`--allow-scripts yes` lets it run `dotnet sln add`. Without it, `dotnet new` asks first, and `--allow-scripts no` prints
the command instead. Run it from the repository root: it adds the project references by searching upwards from there.

## Endpoint conventions

- `POST /items` creates a resource. Require an `Idempotency-Key`.
- `POST /items/{id}/notes` changes an item. Require its ETag in `If-Match` (428 missing, 412 stale). The architecture
  test treats `id` and names ending in `Id` as existing resources on non-GET routes. A replay key may be useful too.
- For repeated changes, keep a module-local `LoadForChangeAsync(id, ifMatch, ct)` returning a union of the tracked
  aggregate, `NotFoundError` and `PreconditionFailedError`. Apply access filters and includes there. Check
  `ifMatch.Matches(entity)` and call `db.UseExpectedVersion(entity, ifMatch)` before returning the entity. After the
  domain operation, still use `db.TrySaveChangesAsync` to catch a competing update.
<!--#if (sampleModule) -->
  See [OrdersDbContext.LoadForChangeAsync](src/Modules/Orders/Starter.Orders/Persistence/OrdersDbContext.cs).
  Both [Cancel](src/Modules/Orders/Starter.Orders/Features/CancelOrder/CancelOrderHandler.cs) and
  [Expedite](src/Modules/Orders/Starter.Orders/Features/ExpediteOrder/ExpediteOrderHandler.cs) check the ETag
  before applying business rules so a stale request returns 412 even if the order is already cancelled.
<!--#endif -->
- For routes with constraints, name the endpoint with `.WithName("GetCalendar")`. Add a case before
  `_ => null` in [AuthorizationRouteSamples.cs](tests/Starter.Testing/AuthorizationRouteSamples.cs).
  This file is shared across modules so the solution-wide policy test and each module's authorization
  matrix use the same values. Group cases by module and add only the values needed to satisfy constraints.
  Keep scenario-specific overrides in the module's optional `routeValues` callback.
  ```csharp
  "GetCalendar" => new Dictionary<string, string> { ["countryCode"] = "ZA", ["year"] = "2030" },
  ```
- Subscribe using the publishing module's Contracts constant, e.g. `<Module>Topic.Name`. In an integration test,
  `builder.Services.AddIntegrationEventDispatch(fixture.RegistryFor(module.Messaging))` brings in upstream publications
  without registering other modules' handlers. Then call `module.AddWorker(builder)` with the fixture's SQL settings.

## Settings

Where a setting lives is decided by who owns it (`docs/runbooks.md` lists the ones people change in Azure):

- **Host settings** (one host reads them): that host's `appsettings.json` and `appsettings.{Environment}.json`.
- **Shared settings** (more than one host reads them): the AppHost's `appsettings.json`, under `SharedSettings`, with
  an overlay per environment under `SharedSettings:Environments:<Development|Testing|Dev|Prod>`. The AppHost sets them
  as environment variables on every app and job, so they roll back with each revision; the tests load the same file.
- **Feature flags and runtime settings** (people change them without a deploy): App Configuration in Azure, the
  `feature_management` and `Runtime` sections of `appsettings.Development.json` locally.
- **Third-party secrets** go in Key Vault. See [external HTTP clients, jobs and test doubles](docs/external-services.md) for wiring and local development.

The apps run as `Development` locally, `Testing` in tests, and `Dev` and `Prod` in Azure.

Use `ConfigureStandardBudget` on a named client to replace the default policy for that client. To make its settings
configurable, bind a small options class of your own (timeouts, retry
count) and [resolve the validated options](docs/external-services.md#timeouts-and-failures) in the
`(services, options)` overload. Binding `HttpStandardResilienceOptions` itself
fails the build with `EXTEXP0001`, because the configuration binding generator reaches its experimental retry budget.

## Caching

Handlers that cache use `HybridCache`, which runs in memory in each replica. Each module job starts with a cold cache.
When a module needs a cache shared across
replicas, add a Redis L2. Handlers don't change, because HybridCache uses any registered `IDistributedCache`:

1. AppHost: `builder.AddAzureManagedRedis("cache").RunAsContainer()`, a private endpoint for it
   (`network.PrivateEndpoints.AddPrivateEndpoint(cache)`), an inbound rule for port 10000 on the private-endpoint
   subnet, and `.WithReference(cache)` on the API and the Worker.
2. `Starter.Platform`'s `AddApplicationCache`: `builder.AddRedisClientBuilder("cache").WithAzureAuthentication().WithDistributedCache()`
   (packages `Aspire.Microsoft.Azure.StackExchangeRedis` and `Aspire.StackExchange.Redis.DistributedCaching`).
3. Record it as a design decision: it's a paid resource in both environments.

## Azure

Each environment (`dev`, `prod`) lives in its own resource group, `rg-<app>-<env>`, where `<app>` is the solution name in lower case with dots as dashes. Set one up once with
`scripts/bootstrap.cs`, signed in as someone who can create resource groups and assign roles in the subscription. An
Entra admin must also grant the deploy identity Microsoft Graph `Application.ReadWrite.OwnedBy`; the script does it when
you can, and otherwise prints the command for an admin.

```
dotnet scripts/bootstrap.cs -- --environment dev --subscription <id> --location <region> --what-if
<!--#if (ci == "github") -->
dotnet scripts/bootstrap.cs -- --environment dev --subscription <id> --location <region> --dev-allowed-ips <your-ip>/32
dotnet scripts/bootstrap.cs -- --environment prod --subscription <id> --location <region> --prod-reviewers <user-or-org/team>
<!--#else -->
dotnet scripts/bootstrap.cs -- --environment dev --subscription <id> --location <region> \
  --oidc-issuer <issuer> --oidc-subject <subject>
<!--#endif -->
```

The script creates the resource group, a deploy identity with a federated credential for your CI system's OIDC token,
and its role assignments. Role Based Access Control Administrator is limited to the roles the AppHost grants, which the
script reads from `aspire publish`. Rerun it when the AppHost starts granting a new role. It is safe to rerun at any
time.
<!--#if (ci == "none") -->

`--oidc-issuer` and `--oidc-subject` must match the token's `iss` and `sub` claims exactly, including any trailing slash.
The issuer defaults to GitHub Actions.
<!--#endif -->
<!--#if (ci == "github") -->

It also creates the GitHub Environment and its variables: the deploy identity's client ID, the tenant, subscription,
location and resource group. There are no secrets. Pushing to `main` deploys dev; prod waits for a reviewer.
<!--#endif -->

It also registers the resource providers the AppHost's resources need on the subscription; the deploy identity can't.

Deploys run `aspire deploy --environment <env> --non-interactive` as the deploy identity. They build the images, apply
the infrastructure, run the migration job, roll out the API and the Worker, then run the `smoke-test` Container Apps
Job, which fails the deploy if it fails. The job also runs every 5 minutes. It checks the API from inside the
environment: `/health/ready` answers 200 and a protected endpoint answers 401 without a token. Locally, start
`smoke-test` from the Aspire dashboard.

The deploy creates the API's app registration with a scope and an app role for each module permission, and an app
role for each module user role. Deploys don't assign them, because that needs much broader Microsoft Graph rights than
the deploy identity has. An admin assigns users to user roles, and services' identities to app roles, in the portal
(Enterprise applications > `<app> API (<env>)` > Users and groups) or with Graph:

```
api=$(az ad sp list --display-name "<app> API (dev)" --query "[0].id" -o tsv)
<!--#if (sampleModule) -->
role=$(az ad sp show --id "$api" --query "appRoles[?value=='Orders.Auditor'].id" -o tsv)
<!--#else -->
role=$(az ad sp show --id "$api" --query "appRoles[?value=='<Module>.Auditor'].id" -o tsv)
<!--#endif -->
user=$(az ad user show --id <user@your-tenant> --query id -o tsv)
az rest --method POST --uri "https://graph.microsoft.com/v1.0/servicePrincipals/$api/appRoleAssignedTo" \
  --body "{\"principalId\":\"$user\",\"resourceId\":\"$api\",\"appRoleId\":\"$role\"}"
```

The user gets the role in tokens issued after the assignment.

A client app of your own, such as a UI, is pre-authorized for the scopes it needs so users aren't asked to consent.
List it per environment in the AppHost's `appsettings.json`. The deploy rejects an app ID that isn't a GUID or a scope no
<!--#if (sampleModule) -->
module declares. Leave out scopes the client doesn't need, such as `Orders.Audit.Read`: Entra puts every
<!--#else -->
module declares. Leave out scopes the client doesn't need, such as `<Module>.Audit.Read`: Entra puts every
<!--#endif -->
pre-authorized scope in the client's tokens.

```json
"Entra": {
  "Environments": {
    "Prod": {
      "PreAuthorizedClients": [
<!--#if (sampleModule) -->
        { "AppId": "<client app ID>", "Scopes": [ "Orders.Read", "Orders.Write" ] }
<!--#else -->
        { "AppId": "<client app ID>", "Scopes": [ "<Module>.Read", "<Module>.Write" ] }
<!--#endif -->
      ]
    }
  }
}
```
<!--#if (ci == "github") -->

GitHub Actions runs:

- `ci.yml` on pull requests: the build, then unit, architecture and contract tests, integration tests, system tests,
  and PSRule for Azure over the dev and prod infrastructure (`ps-rule.yaml`, with justified suppressions in
  `.ps-rule/`). All must pass to merge. Coverage appears in each job's summary.
- `deploy.yml` on pushes to `main`: dev, then prod after approval. Each checks the deploy identity's role condition
  (`bootstrap.cs --check-roles`), then deploys, smoke test included, retrying once.
- `codeql.yml`: CodeQL for C#. Code scanning needs a public repository or GitHub Code Security.
- Dependabot: weekly NuGet, GitHub Actions and .NET SDK updates, at least 14 days old.
<!--#endif -->

Each environment gets alerts, an action group and a "Starter overview" dashboard (Azure Monitor > Dashboards with
Grafana). Every alert links to its section in `docs/runbooks.md`. Optional settings, as GitHub Environment variables
(or environment variables for a local `aspire deploy`):

- `Parameters__alert_emails`: comma-separated addresses the alerts go to.
- `Parameters__alert_webhook` (prod): a webhook for an incident tool.
<!--#if (workflows) -->
- `Parameters__dts_capacity_units` (1–3): a Dedicated Durable Task Scheduler instead of Consumption.
<!--#endif -->
- `Parameters__sql_vcores`, `Parameters__api_max_replicas`, `Parameters__worker_max_replicas`,
  `Parameters__log_retention_days`, `Parameters__ingestion_alert_mb`, `Parameters__messages_per_replica`.
- `Parameters__nat_gateway` (`true`): a NAT gateway on the Container Apps subnet, for a static egress IP.

These are plain settings the AppHost reads (GitHub variable names allow only letters, digits and underscores). An Aspire
parameter you add needs a name of letters, digits and hyphens; read a `Parameters__snake_case` variable into it with
`builder.AddParameterFromConfiguration("kebab-name", "Parameters:snake_case")`, as the dev IP allow list does. A missing
parameter only shows at deploy time, because `aspire publish` skips it.

`docs/data-handling.md` lists where personal data goes and how long it stays.

To remove an environment, including the Entra app registrations that deleting the resource group leaves behind and
this machine's cached `aspire deploy` state for it (`~/.aspire/deployments`), which would make the next deploy skip
provisioning:

```
dotnet scripts/teardown.cs -- --environment dev --subscription <id> --what-if
dotnet scripts/teardown.cs -- --environment dev --subscription <id>
```

`bootstrap.cs`, `teardown.cs` and `dev-token.cs` take `--what-if`, which prints the plan and changes nothing, and `--help`.

## Template provenance

`.boring.json` records how this repository was generated: the Boring .NET Starter template version and commit, the
name and the switches. Each module added with `boring-module` has its own record, `src/Modules/<Name>/.boring-module.json`.
Keep them. A future upgrade script will regenerate the old and new template versions with these
values and merge the difference into the repository. A repository generated from a template installed from its
folder, not from a package, records version `0.0.0-source` and no commit.
