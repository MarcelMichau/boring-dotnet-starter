# Changelog

Changes to the `boring` and `boring-module` templates that a generated project may need to act on. The layout follows
[Keep a Changelog](https://keepachangelog.com/en/1.1.0/). Until the first release, entries go under *Unreleased*,
grouped under a heading that names the change, newest first.

Each entry says what changed. **Breaking** marks a change that stops a project's code or tests from compiling or
passing, or changes the API contract. **Migration** says what a project generated before the change has to do. The
template never edits a migration it has shipped; a schema change comes with a recipe here.

## Unreleased

### The migrations identity is the SQL administrator

Aspire's SQL deployment script is gone, with its administrator identity, storage account, `file` private endpoint, DNS
zone and `deployment-scripts` subnet. The migrations identity is now the SQL server's Entra administrator, and apps and
jobs reference the database with `WithReference(database)`. See
[ADR 0033](docs/adr/0033-make-the-migrations-identity-the-sql-administrator.md).

**Breaking** for AppHost code that uses `Network.DeploymentScripts`, `Data.RuntimeDatabaseVariable` or
`WithRuntimeDatabase`.

**Migration**

1. Copy `Data.cs`, `Networking.cs`, `Jobs.cs` and `Compute.cs` from the AppHost, keeping your own changes, and remove the
   `SqlDeploymentScriptStorage` group from `.ps-rule/`.
2. Deploy. The administrator changes in place.
3. Delete what the deploy no longer uses. Check each name first: these use the default names, with `<app>-<env>` as in
   your resource group.

   ```bash
   rg=rg-<app>-<env>
   az deployment-scripts list -g $rg --query '[].name' -o tsv          # then, for each:
   az deployment-scripts delete -g $rg --name <script> --yes
   az network private-endpoint delete -g $rg -n pep-<app>-<env>-files
   az storage account list -g $rg --query '[].name' -o tsv             # st<app><env> and four characters
   az storage account delete -g $rg -n <storage account> --yes
   az network private-dns link vnet delete -g $rg -z privatelink.file.core.windows.net -n vnet-link --yes
   az network private-dns zone delete -g $rg -n privatelink.file.core.windows.net --yes
   az network vnet subnet delete -g $rg --vnet-name vnet-<app>-<env> -n deployment-scripts
   az network nsg delete -g $rg -n nsg-<app>-<env>-deployment-scripts
   az identity delete -g $rg -n id-<app>-<env>-sql-admin
   ```

4. Optionally rerun `scripts/bootstrap.cs`, so the deploy identity can no longer assign the storage role.

### `aspire deploy` runs the smoke test

A `run-smoke-test` pipeline step starts the `smoke-test` job after the API and Worker roll out, and fails the deploy if
the job fails. Deploys outside GitHub Actions now get the check too.

**Migration** — rename the AppHost's `Migrations.cs` to `DeployJobs.cs` and copy it, copy the last lines of `AddCompute`
in `Compute.cs`, and delete the *Smoke test* step from `deploy-environment.yml`.

### Scripts use the Azure SDK instead of REST calls

`bootstrap.cs` creates the federated credential and `teardown.cs` purges Key Vaults through the Azure SDK. Behaviour is
unchanged. To adopt it, copy both scripts and add
`<PackageVersion Include="Azure.ResourceManager.KeyVault" Version="1.5.0" />` to `Directory.Packages.props`.

### The outbox takes its sequence numbers from EF Core

`OutboxMessage.SequenceNumber` uses EF Core's HiLo generator on the existing sequence, so adding a row with `AddAsync`
numbers it. The schema and the send order are unchanged, and no migration is needed.

**Breaking** for code that calls `Outbox.NextSequenceNumberAsync`, which is gone: leave `SequenceNumber` unset and add the
row with `AddAsync`.

**Migration** — copy `MessagingModel.cs` and the `Outbox` class in `IntegrationEventRegistry.cs`. If you kept the sample,
copy `OutboxRelayTests.cs` too. Keep the sequence's increment at 1, because a larger one breaks the send order.

### `dotnet ef` runs through the MigrationService

`.config/dotnet-ef.json` makes the MigrationService the startup project, so modules no longer need a design-time factory.
`dotnet ef` now finds a module's context only when `ModuleCatalog.All` lists the module, and always needs `-c <context>`,
because it sees every module's context. Existing factories keep working.

**Migration** (optional)

1. Copy `.config/dotnet-ef.json`, and move the `Microsoft.EntityFrameworkCore.Design` reference from the modules and
   `Starter.Platform` to `Starter.MigrationService.csproj`.
2. Delete each `…DesignTimeFactory` class, including the one in `templates/module`.
3. Run `dotnet restore --force-evaluate` and commit the lock files.

### Topics detect duplicates for 5 minutes

The window was 10 minutes in Azure and 5 in the emulator, and is now 5 in both. The next deploy changes existing topics in
place. The inbox still discards a duplicate that arrives later. To adopt it, copy `Messaging.cs` from the AppHost. To keep
10 minutes in Azure, set `DuplicateDetectionHistoryTimeWindow` by run mode, because the emulator rejects more than 5.

### CI runs tests with `dotnet test --test-modules`

`scripts/test.cs` is gone. SDK 11 can select test assemblies by pattern and collect coverage for each.

**Migration** (optional) — copy the three *Tests* steps from `ci.yml`, then delete `scripts/test.cs` and its line in the
solution file. If your test projects build in another configuration, change `Debug` in the patterns.

### Library methods replace feature-gate and ProblemDetails code

`RequireFeature` calls `WithFeatureGate` from `Microsoft.FeatureManagement.AspNetCore`, and the `If-Match`, idempotency and
feature filters declare their responses with `ProducesProblem`. Behaviour and the OpenAPI document are unchanged. The
AppHost no longer suppresses `ASPIREAZURE001`, `ASPIREPIPELINES001` and `ASPIREPROBES001`, which Aspire 17 retired. To
adopt it, copy `FeatureFlags.cs`, `Concurrency.cs` and `IdempotencyEndpoints.cs`, and reference
`Microsoft.FeatureManagement.AspNetCore` instead of `Microsoft.FeatureManagement` in `Starter.Modularity.csproj`.

### The build writes the OpenAPI document

`dotnet build` now writes `openapi/v1.json` with `Microsoft.Extensions.ApiDescription.Server`, so you no longer accept
API changes with `UPDATE_SNAPSHOTS=1`. With `CI=true` the build leaves the file alone and the contract test fails on
drift. The document no longer has a `servers` entry, which only described the test client.

**Breaking** for an API that can't start without a provider key: the build starts it with no secrets, so the build fails.

**Migration**

1. Add `<PackageVersion Include="Microsoft.Extensions.ApiDescription.Server" Version="11.0.1" />` to
   `Directory.Packages.props`.
2. Copy the `OpenApi…` property group, the package reference and the `InvalidateOpenApiDocuments` target from
   `Starter.Api.csproj`.
3. If the API validates a provider key at startup, require it only when `ExternalSecrets:Enabled` is true. The AppHost
   sets that for the hosts that need a key.
4. Copy `OpenApiTests.cs` and `Snapshots.cs` from the contract tests, and the `[openapi/*.json]` section of
   `.editorconfig`.
5. In `templates/module/.template.config/template.json`, replace the instruction to accept the document with
   `UPDATE_SNAPSHOTS=1` by `Then run dotnet build and commit the updated openapi/v1.json.` Update the same advice in your
   `README.md`.
6. Run `dotnet restore --force-evaluate` and `dotnet build`, then commit the lock files and `openapi/v1.json`.
7. If your CI system doesn't set `CI=true`, set it.

### Bootstrap accepts another CI system's OIDC issuer

`scripts/bootstrap.cs` always trusted GitHub Actions' issuer, so with `--ci none` another CI system couldn't sign in.
`--oidc-issuer` sets the issuer and defaults to GitHub Actions. To adopt it, copy `bootstrap.cs` and rerun it with your
issuer and subject: it updates the existing federated credential.

### Unit prices have at most two decimal places

In the Orders sample, SQL rounded a more precise `unitPrice` after the API had returned the order and published its
total. `POST /v1/orders` now returns 400 for it.

**Breaking** for clients that send more than two decimal places. If you kept the sample, copy `PlaceOrderRequest.cs`.

### Dead-letter replay honours `--dry-run` and its filters

- A bare `--dry-run` was ignored, so the Worker's documented `job dlq-replay --subscription … --dry-run` replayed the
  messages. Every spelling of the switch now lists them. The runbook's `DeadLetterReplay:DryRun=true` form always worked.
- `Subject`, `Since` and a small `Max` could end the job before it reached a match, because each dead letter that didn't
  match was released at once and received again. The job now holds those until it finishes.
- The job logs what it replayed even when it fails part-way.

**Migration** — copy `DeadLetterReplay.cs`, `PlatformJobs.cs` and `WorkerJobs.cs`, keeping your solution's namespaces and
jobs. To add the tests, copy `DeadLetterReplayTests.cs`, and `TestHosts.cs` with `ConfigurationRuleTests.cs`.

### Bans on blocking waits and the in-memory EF provider take effect

`BannedSymbols.txt` listed `Task.WaitAll` and `UseInMemoryDatabase` without parameters, which matched no overload, and
banned only the parameterless `Task.Wait()`. It now lists every overload.

**Breaking** for code that calls `Task.Wait(…)` with arguments, `Task.WaitAll` or `UseInMemoryDatabase`: the build fails
with `RS0030`.

**Migration** — copy the new `Task` and `InMemoryDbContextOptionsExtensions` lines, then await the tasks and test against
SQL.

### Shipped orders can't be cancelled or expedited

In the Orders sample with workflows, cancelling or expediting a shipped order now returns 409 with the code
`orders.already-shipped`. Before, both succeeded.

**Breaking** for clients that cancel or expedite shipped orders. If you kept the sample, copy the `Shipped` checks from
`Order.cs`.

### Durable Task spans are exported

The Worker didn't subscribe to the `Microsoft.DurableTask` activity source, so orchestrations and activities were missing
from traces. To adopt the fix, copy the `AddSource` call from `WorkflowsRegistration.cs`.

### Audit cursor, idempotency and smoke-test edge cases

- An audit `cursor` with an out-of-range timestamp returns 400 instead of 500 (`AuditTrail.cs`).
- A request that loses a race for an idempotency key returns 409 `idempotency.in-progress` instead of 500 when the winner
  has already released the key (`SqlIdempotencyStore.cs`).
- The smoke test logs a failed check when the HTTP client times out or its circuit is open, instead of crashing before it
  runs the remaining checks (`SmokeTest.cs`).

### YamlDotNet 18.1.2

**Migration** — add `<PackageVersion Include="YamlDotNet" Version="18.1.2" />` to the
`Security` item group in `Directory.Packages.props` to update the transitive Aspire
dependency. Run `dotnet restore --force-evaluate` from the solution root and commit
the updated lock files. See the [YamlDotNet security advisory](https://github.com/advisories/GHSA-r5w3-c3gf-w53h).

### Azure Login 3.1.1

In `.github/workflows/deploy-environment.yml`, update `azure/login` to `v3.1.1` to keep
OIDC tokens out of Azure CLI process arguments. See the
[Azure Login release notes](https://github.com/Azure/login/releases/tag/v3.1.1).

### Aspire 17.0.2

Update the Aspire package versions in `Directory.Packages.props` and the Aspire CLI in
`.config/dotnet-tools.json` to 17.0.2. Run `dotnet restore Starter.slnx --force-evaluate`
to refresh your lock files, then run `dotnet scripts/restore-tools.cs`.
See the [Aspire security advisory](https://msrc.microsoft.com/update-guide/vulnerability/CVE-2026-118740).

### `AzureNames` owns the Azure name suffix length

**Breaking** for custom AppHost code that reads `AzureNames.SuffixLength` or `AzureName.HasSuffix`. The constant is
now private, and `AzureName` carries a `SuffixLength` instead, which is zero for names without a suffix. Azure
resource names are unchanged.

`workflows.bicep` receives the scheduler's suffix length through a new `schedulerSuffixLength` parameter instead of
repeating `4`. `AzureNamesTests` in the architecture tests cover the naming rules without starting the AppHost.

**Migration** — update `AzureNames.cs`, `Workflows.cs` and `workflows.bicep` together, keeping your solution's
namespaces and the value of `AzureNames.ShortName`. In custom code, test `SuffixLength > 0` in place of `HasSuffix`.
To add the tests, copy `AzureNamesTests.cs`, reference the AppHost from the architecture tests and add an
`InternalsVisibleTo` entry for them in the AppHost project.

### Aspire test fixtures share startup and cleanup

**Breaking** for custom test fixtures that call `StartupDiagnostics.StartWithOneRetryAsync` or
`StartupDiagnostics.DescribeAsync`. Both helpers have been replaced by `StartupDiagnostics.StartAsync`.
The SQL and system test fixtures keep their existing entry points.

**Migration** — update `StartupDiagnostics.cs`, `SqlServerFixture.cs` and the `InternalsVisibleTo` entries in the
Testing project together with `AppFixture.cs`, `ExternalServices.cs` and `StartupDiagnosticsTests.cs`. Keep your
solution's namespaces, stub handlers and AppHost configuration.

For a custom fixture, call `StartupDiagnostics.StartAsync(what, attemptTimeout, build, ready, cancellationToken)`.
Move construction into `build`, which receives the attempt token and returns a fresh, unstarted AppHost.
Move readiness checks into `ready`, which receives the running app and the same token and returns the fixture.
Add anything else `build` creates for an attempt, such as stubs, to a mutable `attemptResources` collection: a failed
start disposes it, and after a successful start the fixture disposes it at cleanup.
Remove the old retry, diagnostics and failed-start disposal logic. The fixture still disposes a successful app
at assembly cleanup. See [fixture startup](docs/reference/tests.md#fixture-startup).

### Authorization tests share denial cases

The permissive-default architecture test now checks that a user with the required role and an unrelated scope gets
403. To adopt this check, update `AuthorizationMatrix.cs` and `AuthorizationPolicyTests.cs` together, keeping your
solution's namespaces. Existing module tests and production authorization policies are unchanged.

### Azure resources use Cloud Adoption Framework names

The AppHost names Azure resources `{abbreviation}-{app}-{env}[-{component}]` instead of Aspire's
`{bicep-identifier}-{uniqueString}`, for example `id-acme-shop-dev-api`, `log-acme-shop-dev` and
`kv-acme-shop-dev-x7k2`. Globally unique types end with four characters of `uniqueString(resourceGroup().id)`. Container
app and job names, Aspire resource names and child resources are unchanged. The new `--azure-short-name` template
option sets the app part; it defaults to the solution name, cut to at most 11 characters ([ADR 0030](docs/adr/0030-name-azure-resources-with-caf-abbreviations.md)).

**Breaking** for deployed environments: a new name makes Azure create a new resource. Deploying this AppHost over an
environment created with the earlier names creates an empty SQL server, Service Bus namespace, Key Vault, App
Configuration store and identities beside the old ones. The apps then use the new, empty resources, and the old ones stay
billed.

**Migration** — for an environment you can recreate (typically dev), tear it down with `scripts/teardown.cs`, then copy
`Infrastructure/AzureNames.cs` (set `ShortName` to your app's short name) and the changes to `AppHost.cs`, `EnvironmentProfile.cs`, `Infrastructure/Data.cs`,
`Infrastructure/Workflows.cs` and `Infrastructure/Bicep/workflows.bicep`, then deploy. For
an environment whose data you need to keep, don't adopt the change: keep your current AppHost. A purge-protected prod Key
Vault or App Configuration store keeps its old name reserved until its scheduled purge date.

### Teardown clears local Aspire deployment state

`scripts/teardown.cs` now deletes this machine's Aspire deployment state for the environment after it deletes the
resource group: each `<env>.json` and `<env>.json.migration` under `~/.aspire/deployments/` (or
`$ASPIRE_HOME/deployments/`) that records the same subscription and resource group. Before, the next local
`aspire deploy` reused that state, skipped provisioning and failed at `login-to-acr-*` against the deleted registry.
`--what-if` lists the files. The script prints paths only, because the files can hold prompted secrets. CI deploys are
unaffected; they never keep state.

**Migration** — copy `scripts/teardown.cs` from the template, keeping your solution's names, and run
`dotnet build scripts/teardown.cs`. If you already tore down an environment and a local deploy now fails at
`login-to-acr-*`, run the new teardown with `--what-if` to list the stale files, then delete them. Alternatively, run that
one deploy with `aspire deploy --environment <env> --clear-cache`, which doesn't save state. If the registry login then
fails with `Name or service not known`, the resolver is still caching the earlier miss; wait or flush it and deploy
again.

### CodeQL Action and Scalar security updates

In existing generated repositories, update the `github/codeql-action` references in
`.github/workflows/codeql.yml` and `.github/workflows/ci.yml` to `v4.39.7` to address
[GHSA-r4rr-x8p7-qv2x](https://github.com/github/codeql-action/security/advisories/GHSA-r4rr-x8p7-qv2x).
Update `Scalar.AspNetCore` to `3.5.2` in `Directory.Packages.props` and regenerate the
NuGet lock files. The bundled API Reference includes the fix for
[GHSA-mqgg-g8cc-9mm2](https://github.com/scalar/scalar/security/advisories/GHSA-mqgg-g8cc-9mm2).

### Scalar link in the local Aspire dashboard

The `api` resource links directly to Scalar. To add the shortcut to an existing solution, copy the `WithUrl` call from the local branch of [Compute.cs](template/content/boring/src/Hosts/Starter.AppHost/Infrastructure/Compute.cs).

### NuGet package auditing during restore

Generated solutions and file-based scripts fail restore on low, moderate, high and critical advisories in direct or transitive dependencies.

**Migration** — merge `NuGetAudit=true`, `NuGetAuditMode=all`, `NuGetAuditLevel=low` and the `NU1901`–`NU1904` entries in `WarningsAsErrors` into the root and `scripts/` copies of `Directory.Build.props`. Run `dotnet restore --force` in the solution root and rebuild any file-based scripts you use. Update vulnerable dependencies and commit any resulting lock-file changes.

### Architecture rule numbers and banned-API messages

The architecture tests now share one rule numbering, listed in the template's testing documentation. Failure messages that cited rule 9 (the API and Service Bus), 10 (the module catalog) and 11 (`Starter.Platform`) now cite rules 7, 19 and 20, and the service-defaults, module-catalog, entity-configuration and settings tests cite rules 20, 21 and 22. The banned-API messages in `BannedSymbols.txt` and `BannedSymbols.EnvironmentChecks.txt`, and the PSRule suppression synopses, no longer name design documents that generated projects don't have. Nothing to migrate; copy the new messages if you keep the old files.

### Provider validation and packed source revision

- For a dedicated budget that a single standard HTTP handler always reads at startup, keep
  `Validate(...)` and remove the extra `ValidateOnStart()` to report invalid settings once.
  Keep separate startup validation for credentials. Store provider keys outside `Runtime:`
  because Azure App Configuration can override Key Vault there.
- Packing rejects a nonempty `SourceRevisionId` unless it has 40 hexadecimal characters and
  matches the checkout commit when Git metadata is available. Omit the override in a checkout.
- The generated README explains which route samples belong in the shared authorization file
  and which overrides belong in module tests.

### Worker shutdown in system tests

- If Orders tests intermittently fail with "Failed to stop resource", update `AppFixture.cs`,
  `OrderMessagingTests.cs` and `OrderRedeliveryTests.cs` together. The tests now wait for Aspire
  to confirm that the Worker stopped even when its stop command reports failure.

### Authorization route samples and HTTP resilience options

- Add `AuthorizationRouteSamples.cs` alongside the updated `AuthorizationMatrix.cs`. Move constrained
  route values needed by both authorization suites into the shared map, keyed by endpoint name.
  Existing matrix callbacks still override individual parameters. Remove local policy-test workarounds.
- `ConfigureStandardBudget((services, options) => ...)` can read validated module settings. Existing
  single-argument callbacks still work. The external service guide explains provider-key precedence.
- The no-sample quickstart now uses a placeholder scope. The [upgrade recipe](docs/guides/upgrade.md)
  preserves local secret-store IDs. Packing warns if the SDK cannot determine the source commit.

### External HTTP services and job-scoped access

- **Breaking for projects relying on implicit vault grants.** API and Worker lose unconditional Key Vault read access.
  **Migration** — declare each provider with `RequiresSecrets: true` and its callers before updating AppHost.
  Include the service name in each consuming job. Check published role assignments, remove obsolete grants,
  rerun bootstrap for new roles and populate the vault over the private network before enabling required keys.
  Give ServiceDefaults a unique user-secrets ID per solution. Keep the API's signing ID separate.
- Copy the HTTP helper and job cache wiring. Replace named `-standard` option overrides with
  `ConfigureStandardBudget`. A default handler installed globally can share one pipeline across clients.
  Update central references and regenerate package locks. Review the smoke job's now-effective longer deadline.
- Add Contracts topic constants with existing values, preserving deployed topics and schemas. Bring over the
  fixture overloads, startup tests, loopback stubs and optional 503 mapping. Supply synthetic settings for tests.
  No shipped migrations change. See the [generated guide](template/content/boring/docs/external-services.md).
- The Orders sample shares `OrdersDbContext.LoadForChangeAsync` between Cancel and Expedite.
  Existing projects can adopt the pattern locally. No API or database changes are required.

### Scripts on .NET

- The generated repository's Bash scripts are now .NET file-based apps, like `scripts/bootstrap.cs`.
  `.config/restore-tools.sh` is `scripts/restore-tools.cs`, and `.github/scripts/test.sh` is `scripts/test.cs`, which
  expands project patterns such as `'tests/Modules/*/*.Tests'` itself. `.github/scripts/coverage-summary.sh` is gone:
  each CI job calls `dotnet reportgenerator` with a `-reports` glob when coverage files exist. **Migration:** copy
  `scripts/restore-tools.cs` and `scripts/test.cs`, update `ci.yml` and `deploy-environment.yml` from the template
  (`bash .config/restore-tools.sh` becomes `dotnet scripts/restore-tools.cs`), then delete the three Bash scripts.
  `.ps-rule/analyse.ps1` is unchanged.

### Template simplifications

- **Breaking for customised AppHosts:** `EntraRegistrations` was removed. `AddIdentity` and `AppDependencies.Entra`
  now expose the primary `IResourceBuilder<AzureBicepResource>?` directly. **Migration:** remove the extra
  `.Entra` access. If you used `.PreAuthorization`, retain the optional builder inside `AddIdentity` for that
  customization. Update `Data.cs`, `Compute.cs` and `Jobs.cs` together. Apps and jobs now call
  `Data.RuntimeDatabaseVariable` to set the SQL connection without adding runtime owner grants.
- New module integration tests use `Starter.Testing.ModuleApiFixture`. **Migration:** when updating an existing
  solution's `templates/module`, copy the shared fixture into its testing project at the same time. Existing
  module tests can keep their own assembly hooks until you choose to adopt the fixture.
- The three file-based scripts use `#:include`. **Migration:** copy `scripts/shared/` alongside the entry points
  when updating scripts or packaging them for a runner. The commands and arguments are unchanged.
- Startup validation uses `AddOptionsWithValidateOnStart<TOptions, TValidator>`. If you registered a custom
  validator before the messaging or migration setup, the built-in validator now runs alongside it. Check any
  customizations that relied on replacing the default validator.

### Route parameters, delegated-only endpoints and module records

- **Breaking:** `AuthorizationMatrix.PathFor(endpoint)` is now `PathFor(endpoint, services)`. Each route parameter
  gets the first sample value its constraints accept, so `{id:int}` routes reach authorization instead of answering 404.
  **Migration:** pass the app's services, for example `AuthorizationMatrix.PathFor(endpoint, api.Services)`.
- `RequirePermission(permission, userRole?, delegatedOnly: true)` refuses services even with the `.All` app role.
  `RequiredPermissionMetadata` gains `DelegatedOnly`; the authorization matrix and the API docs read it.
- Each module generated from now on has `src/Modules/<Name>/.boring-module.json` (template version, commit, name,
  `withExample`). **Migration (optional):** for an existing module, add the file by hand with the version and commit
  of the template that generated it, if you know them.
- The generated README and `docs/data-handling.md` no longer mention Orders when the sample module is left out.
- `templates/module/src/Modules/ModuleName/.boring-module.json` is plain JSON: `withExample` is filled in by a generated
  symbol instead of `//#if` lines, which linters and JSON parsers rejected.

### Test startup diagnostics

- `SqlServerFixture` and the system tests' `AppFixture` retry a failed start once, then throw
  `StartupFailedException` with every resource's state and log tail (`StartupDiagnostics`).

### Small defaults and hooks

- **Breaking (API contract):** the API reads and writes JSON numbers strictly (`JsonNumberHandling.Strict`). A number
  sent as a string gets a 400, and OpenAPI types numbers as `integer`/`number`, not `integer | string`.
  **Migration:** regenerate clients from `openapi/v1.json` and accept the new snapshot. To keep the old behaviour, set
  `JsonNumberHandling.AllowReadingFromString` after `AddApiPlatform`.
- `AddApiPlatform(configureAuthentication)` adds a second issuer without editing `Starter.Platform`.
- `Api:Docs:OAuth:Authority` points the docs sign-in at another authority.
- `IdempotencyEndpoints.Lease` (60 s) is public.
- `entra-preauth.bicep` takes `docsClientId` and `clients`; the AppHost reads
  `Entra:Environments:<Dev|Prod>:PreAuthorizedClients`. **Migration:** a project that edited `entra-preauth.bicep` to
  add a client moves the client to that configuration (fixed app IDs only).
- `bootstrap.cs` names roles from Azure's role definitions.
- `deploy-environment.yml` passes every `Parameters__*` variable the GitHub Environment has, not only
  `Parameters__dev_allowed_ips`.

### Template provenance

- `.boring.json` at the repository root records the template version, commit, name and switches. **Migration
  (optional):** add it by hand to a project generated earlier.

### Authorization extension points

- `RequirePermission` attaches one explicit policy per endpoint, so replacing the default policy no longer drops the
  scope check.
- **Breaking:** audit endpoints require a user role. The architecture rules fail for a module whose audit endpoint
  has none. **Migration:** for each existing module, add `<Module>Roles` with `Auditor = "<Module>.Auditor"` and
  `All = [Auditor]` to its Contracts project, return `<Module>Roles.All` from the module's `UserRoles`, and change the
  audit endpoint to `.RequirePermission(<Module>Permissions.AuditRead, <Module>Roles.Auditor)`. Tests that read the
  audit trail need a caller with the role: `TestCaller.User(<Module>Permissions.AuditRead) with { UserRoles =
  [<Module>Roles.Auditor] }`. After deploying, assign the role to the users who read audit trails (README, Azure).
- `TestCaller`, `TestTokens.Create(caller)` and `ApiFactory.CreateClient(caller)` describe any test caller;
  `dev-token.cs` gains `--user-role` and `--claim`.

### Messaging robustness

- **Breaking:** `Outbox.Add` is `Outbox.AddAsync`. It throws `ArgumentException` for an ordering key that's empty or
  over 128 characters, or a payload over 192 KB. **Migration:** `await outbox.AddAsync(...)` and return the task from
  publishers.
- **Breaking:** `ReplayTo` is `DeliverTo`; `TargetedCopy` replaces `DeadLetterReplay.Copy`.
- **Breaking (schema):** the outbox is relayed in sequence order. `OutboxMessages` has a `SequenceNumber` primary key
  from a per-module `OutboxSequence`, `Id` has a unique index, the unsent-rows index is on `SequenceNumber`, and
  `OrderingKey` is `nvarchar(128)`. This shipped as an edit to the initial migrations, so an existing module doesn't get
  it. **Migration:** for each existing module, and with the building-block code updated, run
  `dotnet ef migrations add OutboxSequenceOrder` for the module's context. EF gives the new column a default of `0`,
  which fails as soon as two unsent rows exist, so add this to the generated `Up` after the `AddColumn` for
  `SequenceNumber` and before the `AddPrimaryKey` (replace `<schema>`):

  ```csharp
  migrationBuilder.Sql("""
      WITH ordered AS (SELECT SequenceNumber, ROW_NUMBER() OVER (ORDER BY OccurredAt, Id) AS n FROM [<schema>].[OutboxMessages])
      UPDATE ordered SET SequenceNumber = n;
      DECLARE @restart nvarchar(200) = N'ALTER SEQUENCE [<schema>].[OutboxSequence] RESTART WITH '
          + CAST((SELECT ISNULL(MAX(SequenceNumber), 0) + 1 FROM [<schema>].[OutboxMessages]) AS nvarchar(20));
      EXEC sp_executesql @restart;
      """);
  ```

  It numbers existing rows in the order they occurred and starts the sequence after them. Check first that no
  `OrderingKey` is longer than 128 characters, or the column change fails. Tested on the template's SQL container
  image with sent and unsent rows.
- Failed relay batches back off (doubling, up to 1 minute) while keeping the module's lock.
- `RetryLater` and in-process exhaustion schedule delayed redelivery after `Messaging:RedeliveryIntervals` (default 1,
  5 and 15 minutes), then dead-letter as `retries-exhausted`.
