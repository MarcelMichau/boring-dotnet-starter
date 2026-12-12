# Ridgeline trial recommendations

Review of [the local trial](ridgeline-lob-trial.md) against **e2ab497**, the same revision the trial used. Start with job cache registration, safe migration instructions, a tested HTTP timeout recipe and a way to substitute clients in tests. Use those to prove one small external-service declaration before expanding the generated sample.

This is a source review. I checked the generated application's relevant code, installed package metadata and upstream docs. The 211 passes, elapsed times and live results are the trial's observations. I did not rerun the app, publish infrastructure or test Azure. The two owner corrections supersede the original diagnoses.

**Reading the evidence.** File references are relative to [the template](../../template/content/boring/) unless prefixed with `docs/`, `eng/` or “root”. Bare filenames refer to the project just named. References explicitly attributed to Ridgeline are to the trial checkout. Design citations point into [docs/design](../design/). API sketches are proposals unless described as existing.

> 🧠 **From Hindsight memory (Unify Worker job composition before Phase 8)** — AppHost and Worker share typed job declarations, and Worker registers only the selected job.

The current implementation confirms this in `src/BuildingBlocks/Starter.Platform/Jobs/PlatformJobs.cs:29–55` and `src/Hosts/Starter.Worker/Jobs/WorkerJobs.cs:16–29,41–52`. Keep that boundary. A job needing a forecast should not inherit every API dependency.

## 1. External HTTP services

**Confirmed for AppHost composition.** `src/BuildingBlocks/Starter.Modularity/IModule.cs:11–29` lets modules register runtime services. It has no resource hook. `src/Hosts/Starter.AppHost/Infrastructure/Compute.cs:61–109,155–157` creates the apps and calls `AddJobs` on both paths. `src/Hosts/Starter.AppHost/Infrastructure/Jobs.cs:27–65` wires each job. `src/BuildingBlocks/Starter.Modularity/Jobs/Jobs.cs:11–23,38–51` defines flags and a registration delegate. An enum cannot implement `JobAccess.External(name)`. Outbound calls already get discovery and telemetry (`src/Hosts/Starter.ServiceDefaults/Extensions.cs:33–37,54–67`). Plain options work today.

**Recommend · should / M.** Add a default-empty declaration beside `IModule.Jobs`. Keep all Aspire types in AppHost. Illustrative module code after adding an optional trailing argument to `JobDescription.For`:

```csharp
public IReadOnlyList<ExternalHttpService> ExternalServices =>
    [new("forecast", UseInApi: true), new("holidays", UseInApi: true)];

public IReadOnlyList<JobDescription> Jobs =>
    [JobDescription.For<WeatherWatchJob>("weather-watch", "0 4 * * *",
        JobAccess.Database, AddWeatherWatch, externalServices: ["forecast"])];
```

- Use explicit API and long-running Worker flags, both defaulting to false. Resolve addresses once from an AppHost-owned `ExternalServices:<name>:Url` wiring section. Validate resource names, absolute HTTPS origins without credentials, duplicate/conflicting definitions and unknown job references before building. A shared provider has one URL and the union of declared consumers. Split client registration by use. Ridgeline's `SchedulingModule.cs:48–53,70–72,83–106` registers both clients through `AddCore` for API, Worker and job, even though the watch job only calls forecast. Registering or validating every provider there would defeat selective wiring. Keep business options and cache durations under normal host/shared settings.
- Compose once in `Compute.cs`. Call [`AddExternalService(name, uri)`](https://aspire.dev/reference/api/csharp/aspire.hosting/externalservicebuilderextensions/) once per name and [`WithReference(resource)`](https://aspire.dev/reference/api/csharp/aspire.hosting/resourcebuilderextensions/) only on callers. Pass the lookup to `AddJobs` before its local/Azure split. Exclude migrations, smoke and unrelated jobs. Do not gate startup on optional provider health.
- Show a named [typed client](https://learn.microsoft.com/en-us/dotnet/core/extensions/httpclient-factory) using `https://forecast` and relative paths, with the forecast registration called by `AddApi` and `AddWeatherWatch`. Keep credentials, cache keys, DTOs and the choice between 503 and `Unchecked` in the module. Put a runnable example in `eng/fixtures/orders-modules` and a short recipe in the generated README. Keep default Orders and `--with-example` offline.

**Design.** Additive extension to `design-solution-layout.md:71–80,180` and `decisions.md:40,115`. Record the proposed AppHost URL section as deployment wiring under `design-configuration.md:27–42`. A second general-purpose settings store or module callbacks into Aspire would change those decisions. No new template switch.

**Prove.** Extend `eng/verify-template.cs:318–345` (`orders-modules`) with API-only, API-plus-job and unused-host assertions. Test invalid declarations and the empty catalog. Check the resolved discovery address in a real request (item 5), then inspect dev/prod `aspire publish` output under `VERIFY_INFRA=1` for the reference on exactly the intended containers. A dashboard node alone proves little about deployment.

## 2. Per-client resilience

**Confirmed, with an existing precedent.** `src/Hosts/Starter.ServiceDefaults/Extensions.cs:34–37` installs the [standard handler](https://learn.microsoft.com/en-us/dotnet/core/resilience/http-resilience) globally with a 30-second total timeout and three retries. `Directory.Packages.props:72` pins 11.1.0. I checked its net11.0 assembly metadata. [`RemoveAllResilienceHandlers`](https://learn.microsoft.com/en-us/dotnet/api/microsoft.extensions.dependencyinjection.resiliencehttpclientbuilderextensions.removeallresiliencehandlers?view=net-11.0-pp) carries `EXTEXP0001` there, and `Directory.Build.props:7` treats warnings as errors. `README.md:161–163` covers a separate binding-generator problem. **`src/BuildingBlocks/Starter.Platform/Jobs/SmokeTest.cs:78–85` already configures `SmokeTest-standard`.** The naming dependency already exists.

**Recommend · must / S.** Document and test the existing pattern first. If shipping a helper, put it in `Starter.Modularity` with a central-version package reference so Platform and modules can both use it. An `IHttpClientBuilder` extension can derive the name from the actual registration:

```csharp
// Inside ConfigureStandardBudget(this IHttpClientBuilder client, ...)
client.Services.Configure<HttpStandardResilienceOptions>($"{client.Name}-standard", o =>
{
    o.TotalRequestTimeout.Timeout = TimeSpan.FromSeconds(5);
    o.AttemptTimeout.Timeout = TimeSpan.FromSeconds(2);
    o.Retry.MaxRetryAttempts = 1;
    o.Retry.Delay = TimeSpan.FromMilliseconds(200);
});
```

Use the numbers only as a GET example. Accept a configure delegate, return the builder and migrate smoke with its existing longer budget. Bind application-owned validated options if configurable. Keep one handler. The documented configure overload applies when adding a handler, and adding a second one would stack policies. Treat the suffix as an implementation detail.

**Design.** Preserves `decisions.md:16` and `design-solution-layout.md:34,43,80`. A module-facing helper in ServiceDefaults violates `tests/Starter.ArchitectureTests/DependencyRuleTests.cs:54–76`.

**Prove.** In `Starter.BuildingBlocks.Tests` exercise real factory-created clients with scripted handlers. Force transient failures and count sends for the short client and an untouched client. Verify timeout/cancellation, invalid budgets, smoke's separate policy and warnings-as-errors. A test reading back the same options name would miss a library rename.

## 3. Job host caching

**Confirmed.** `src/BuildingBlocks/Starter.Platform/ApiPlatform.cs:76` and `src/Hosts/Starter.Worker/WorkerHost.cs:19` call `AddApplicationCache`. `src/Hosts/Starter.Worker/Jobs/WorkerJobs.cs:41–52` omits it. The helper currently just registers HybridCache (`src/BuildingBlocks/Starter.Platform/Caching.cs:8–11`). Ridgeline worked around this in `SchedulingModule.cs:96–100`.

**Recommend · must / S.** Call `builder.AddApplicationCache()` before module job registration in `WorkerJobs.CreateBuilder`. Keep the registration inside the module branch if platform jobs have no use for it. State in `README.md:167–175` that [in-memory HybridCache](https://learn.microsoft.com/en-us/aspnet/core/performance/caching/hybrid?view=aspnetcore-10.0) starts cold on each job invocation. An hour's TTL cannot carry a result between processes. Keep any future Redis wiring opt-in.

**Design.** Consistent with `decisions.md:38,111` and `design-api-pipeline.md:170`. No paid L2 or access change.

**Prove.** Extend the job loop in `tests/Starter.ArchitectureTests/ConventionRuleTests.cs:76–83` using `TestHosts.cs:53–61`. Resolve HybridCache and the scoped `IJob` with fake wiring, without starting hosted services. Include a generated module job whose typed client actually requires the cache, and assert two same-key reads make one request. Existing option checks alone cannot establish this.

## 4. Expected outages and HTTP 503

**Confirmed.** `src/BuildingBlocks/Starter.SharedKernel/Errors.cs:4–15` and `src/BuildingBlocks/Starter.Modularity/ProblemMappings.cs:9–43` lack an unavailable case. The general mapping is internal. `src/BuildingBlocks/Starter.Modularity/Idempotency/IdempotencyEndpoints.cs:70–72,103–106` already demonstrates `Retry-After` and abandons 5xx claims.

**Recommend · should / S.** Add `UnavailableError(string Code, string Detail, TimeSpan? RetryAfter = null)` to SharedKernel and `ToProblem(this UnavailableError error, HttpResponse response)` in Modularity. Return the existing problem shape with status 503. Set a positive delay as whole seconds rounded up, invariant, only when known. Document `.ProducesProblem(503)` on affected endpoints. Keep provider payloads out of details. Geocoding and holidays block their operations. Forecast failure remains a successful booking with `Unchecked`. Propagate caller cancellation.

**Design.** Seek approval to extend the shared list and status table in `design-solution-layout.md:121–129` and `design-api-pipeline.md:140–151`. Two modules duplicated the same HTTP mapping. Preserve handler-specific unions and the generic 500 path for bugs. Until approved, module-specific cases are allowed.

**Prove.** Assert problem code, safe detail, optional header and OpenAPI snapshot. In a module integration test fail a create with 503, recover, retry the same key and payload, then replay. Assert one committed aggregate and one outbox event where applicable. Test the nonblocking branch separately.

## 5. Test doubles at two boundaries

**Confirmed for the assembly fixture.** `tests/Starter.Testing/ModuleApiFixture.cs:17–33` constructs `new ApiFactory(Sql.Settings)` before migrations. `tests/Starter.Testing/ApiFactory.cs:7–19` is extensible and already merges settings. Individual tests can use [`WithWebHostBuilder` and `ConfigureTestServices`](https://learn.microsoft.com/en-us/aspnet/core/test/integration-tests?view=aspnetcore-11.0), but that creates a separate factory.

**Recommend · must / S.** Add the trial's optional `Func<IReadOnlyDictionary<string, string?>, ApiFactory>? createApi = null` after the cancellation token and use `createApi?.Invoke(Sql.Settings) ?? new ApiFactory(Sql.Settings)`. Show a subclass calling `base.ConfigureWebHost(builder)` first and replacing a module interface in `ConfigureTestServices`. Preserve migration and disposal ownership. Avoid shared mutable outage flags across parallel test classes.

**System tests · partly overstated · should / M.** `tests/Starter.SystemTests/AppFixture.cs:25–55` already edits resource environments before build. No production AppHost edit is necessary for Ridgeline's configurable base addresses. Start a test-owned loopback Kestrel stub on a dynamic port. Override the existing `Scheduling__ForecastBaseAddress` and equivalent keys for all callers, or after item 1 replace the discovery entry `services__forecast__default__0` in the final resource environment. Match client scheme and trust, use loopback-only HTTP solely with an explicit test address if needed. Reject unmatched calls, require every external reference to have a stub, and dispose the server on retries and cleanup. No real credentials or public traffic.

**Design.** Both fit `design-testing.md:7,14–17,52–56,75–76,149–151`. Keep real SQL, Service Bus and processes. Use handwritten doubles at the third-party boundary.

**Prove.** Run the existing fixture unchanged and with a subclass. Verify SQL migrations, auth and a simulated outage. In `orders-modules` extend the cross-module flow with the stub and use `AppFixture.RunJobAsync` and `EventuallyAsync` (`AppFixture.cs:86–103`). Assert HTTP request counts and a persisted downstream result after broker delivery, including a duplicate delivery. Ridgeline's equivalent is quote acceptance → one work order → weather watch.

## 6. Removing the example feature

**Confirmed failure mode, conditional on manual deletion.** `templates/module/_template.config/template.json.in:36–46` excludes example files for a plain module. `templates/module/src/Modules/ModuleName/Starter.ModuleName/Persistence/Migrations/ModuleNameDbContextModelSnapshot.cs:17–21,172–198` gates both `LastMigrationId` and the entity. `20261203163353_AddModuleNameItems.cs:12–13` creates the table. The two generated variants are coherent. Deleting migration files alone leaves the model diff based on a table that a fresh database will never get.

**Recommend · must / S.** At `README.md:111–130` and in the module post-action (`template.json.in:98–101`), suggest learning in a disposable module and starting the real one without the example. For an existing example:

1. If the migration is the latest, **unshipped and known never applied**, keep the project buildable and run `dotnet ef migrations remove --offline -p src/Modules/Billing/Starter.Billing -c BillingDbContext` before removing the example domain, mappings, endpoints and tests. Inspect the reverted snapshot, then scaffold the replacement and review its SQL. The template substitutes the chosen root name for `Starter`. Preserve the original `withExample` provenance for future upgrades (`design-template.md:51`).
2. If files were deleted, restore a consistent migration/designer/snapshot set from source control first. Unwind only known disposable, unapplied additions newest first. If already applied to a disposable local database, explicitly roll that database back to the preceding migration or recreate the disposable database first.
3. For shared or shipped history, retain the migrations. Retire the feature with a reviewed, backward-compatible follow-up migration and an explicit data-retention plan.

[EF Core 11](https://learn.microsoft.com/ef/core/miscellaneous/cli/dotnet) supports `--offline`. `--force` can roll back a database or continue with code-only changes after a connection error. The design-time factory even uses `Server=design-time-only` (`templates/module/src/Modules/ModuleName/Starter.ModuleName/Persistence/ModuleNameDbContext.cs:44–49`). Do not prescribe two forced removals.

**Design.** Upholds `decisions.md:3,133` and `design-template.md:49–53`. No migration rewrite or destructive template switch.

**Prove.** In a disposable copy of the `modules` case (`eng/verify-template.cs:39–46,262–300`), exercise removal, strip the example feature, scaffold a replacement, inspect `Up` for an orphan drop and migrate empty SQL. Check `dotnet ef migrations has-pending-model-changes` too. That last check alone misses a bad migration after the snapshot catches up.

## 7. Constrained routes in the authorization matrix

**Confirmed for uncovered constraints.** `tests/Starter.Testing/AuthorizationMatrix.cs:14–18,92–116` checks real constraints against a fixed set. The caller hook cannot supply route values. `tests/Starter.ArchitectureTests/AuthorizationMatrixPathTests.cs:17–45` already covers several constraints and the failure path.

**Recommend · should / S.** Add a test-only overload taking `Func<RouteEndpoint, IReadOnlyDictionary<string,string>?>`. Pass its result through `PathFor`. Prefer explicit values for the matching route, keep defaults for omitted keys and validate the completed values against constraints. Name the route, parameter and override hook on failure. For the calendar supply `countryCode = "ZA"` and `year = "2030"`. Avoid production metadata and a growing list of guesses.

**Design.** No change to `decisions.md:24` or `design-testing.md:101–106`. Preserve caller arrangement and all permission checks.

**Prove.** Extend the path tests with a combined length/range route, invalid override and another route using the same parameter name. Exercise actual routing and the full unauthorized, forbidden and authorized matrix. An authorized 404 alone is weak evidence (`AuthorizationMatrix.cs:80–84`).

## 8. Cross-module dispatch in module tests

**Confirmed for an isolated consumer registry.** `src/BuildingBlocks/Starter.Messaging/IntegrationEventRegistry.cs:43–70` correctly requires the publisher, matching subject and CLR type. `templates/module/src/Modules/ModuleName/Starter.ModuleName/ModuleNameModule.cs:26` uses the internal context's schema (`templates/module/src/Modules/ModuleName/Starter.ModuleName/Persistence/ModuleNameDbContext.cs:14–16`). Even `eng/verify-template.cs:336–340` injects a literal `"orders"`. Ridgeline repeated a stand-in publication in `SchedulingApi.cs:43–44` and `ScheduleWorkOrderTests.cs:201–202`.

**Recommend · should / S.** Generate `public static class ModuleNameTopic { public const string Name = "modulename"; }` in the module's Contracts project. Use it for publisher and consumer, including Orders and the Billing fixture. Preserve current topic strings and SQL schemas. No messaging dependency in Contracts.

Reuse the real catalog indirectly. `src/Hosts/Starter.Api/ApiHost.cs:15` calls `AddOutboxMessaging`, which registers the complete registry as a singleton (`src/BuildingBlocks/Starter.Messaging/MessagingRegistration.cs:12–20`). In `Starter.Testing` add a `ModuleApiFixture` helper along these lines:

```csharp
var all = Api.Services.GetRequiredService<IntegrationEventRegistry>().Modules;
var sources = consumer.Subscriptions.Select(s => s.Topic).ToHashSet(StringComparer.Ordinal);
return new IntegrationEventRegistry([
    consumer,
    .. all.Where(m => m.Topic != consumer.Topic && sources.Contains(m.Topic))
          .Select(m => m with { Subscriptions = [] })
]);
```

Here `consumer` is the tested `MessagingDescription` record (`src/BuildingBlocks/Starter.Messaging/MessagingDescription.cs:9–10`). Keeping only upstream publications avoids registering unrelated consumers and their dependencies in `AddIntegrationEventDispatch` (`MessagingRegistration.cs:26–35`). For tests without an API fixture, pass explicit contract publications. Never infer publisher truth from the consumer.

**Design.** Preserves `design-messaging.md:71–78` and `design-solution-layout.md:71–72`. Weakening production validation or referencing the publisher implementation would conflict.

**Prove.** Add a Billing dispatch integration test in `orders-modules`. Deliver the same message twice and assert one effect. Test a self-subscription, a source with its own subscriptions, missing publication and wrong source. Retain the real broker check in `eng/fixtures/orders-modules/OrderMessagingTests.Billing.cs:6–10`.

## 9. First paid provider and its secret

**Confirmed implementation and documentation gap.** The design already chooses a provider. `src/Hosts/Starter.AppHost/Infrastructure/Configuration.cs:16–22,43–61` creates private `kv` only in Azure. `Compute.cs:124,130,200–212` gives API and Worker a reference and Secrets User. `src/Hosts/Starter.AppHost/Infrastructure/Jobs.cs:52–65` omits vault access. `Directory.Packages.props:12–24` includes the hosting integration, with no corresponding app-side provider call in the host builders. `README.md:157` says only where secrets belong. No trial API needed a key.

**Recommend · must / S for guidance, should / M for a tested opt-in example.**

- **Azure.** Follow `design-configuration.md:204–206`. Add [`Aspire.Azure.Security.KeyVault`](https://aspire.dev/integrations/cloud/azure/azure-key-vault/azure-key-vault-client/) through central package management and the consuming host layer when first needed. Call `builder.Configuration.AddAzureKeyVaultSecrets("kv")` before binding validated client options. Guard the provider by the declared requirement and vault wiring so startup tests can supply synthetic options without contacting Azure. The receiver is the configuration manager. [`Forecast--ApiKey` maps to `Forecast:ApiKey`](https://learn.microsoft.com/en-us/aspnet/core/security/key-vault-configuration?view=aspnetcore-11.0). Populate the secret out of band from an authorized private-network path. Document rotation by new revision and a first-deploy sequence that provisions the vault before requiring the key.
- **Scope.** Tie vault use to an explicit secret requirement on the service from item 1. Wire the vault and managed-identity read role to the selected job only if needed. Review existing blanket API/Worker grants before storing anything. The configuration provider lists and loads secrets. A prefix filter limits loaded keys. The identity retains its vault-wide permissions. Require a separate vault or another access boundary if providers need isolation. Keep plaintext out of URLs, settings files, environment variables, logs, CI and deployment state.
- **Local.** Default to the stub. For a real development key, document an explicit Development-only user-secrets source shared by the consuming API and Worker via a dedicated marker assembly and `AddUserSecrets<TMarker>()`. Job mode runs the Worker. The API already has its own user-secrets ID (`src/Hosts/Starter.Api/Starter.Api.csproj:4`), while `src/Hosts/Starter.Worker/Starter.Worker.csproj:1–10` has none. Keep JWT signing material separate and load only development provider keys from the shared source. [User secrets are unencrypted](https://learn.microsoft.com/en-us/aspnet/core/security/app-secrets?view=aspnetcore-11.0). Require approval for this local exception before using real keys.

**Design.** Azure provider follows `decisions.md:139,160` and `design-configuration.md:27,206`. The trial's secret parameter → environment variable conflicts with the explicit prohibition. Clarify the local exception against `design-configuration.md:81` and approve changes to the identity matrix in `design-environments.md:69,127` before implementation. Avoid changing vault provisioning or enabling public access as a side effect.

**Prove.** Fake configuration in startup tests, never a real vault. Missing required key must fail safely only for consumers. Test local and Testing separation, override order and redaction. Inspect published role assignments, references and absence of a synthetic secret value, including on nonconsumers. Private connectivity and rotation remain deployment checks, unverified by a local publish.

## 10. Smaller notes

### 10a. First development token

**Partly confirmed · should / S.** `README.md:25–55` starts Aspire before token creation. `scripts/dev-token.cs:80–87,114–124` invokes [`dotnet user-jwts`](https://learn.microsoft.com/en-us/aspnet/core/security/authentication/jwt-authn?view=aspnetcore-11.0), which stores signing material in user secrets. `src/BuildingBlocks/Starter.Platform/ApiPlatform.cs:185` uses JwtBearer and `src/Hosts/Starter.Api/appsettings.Development.json:25–29` sets the issuer and audience. This supports the cold-start explanation. It does not prove every running process misses reloads.

**Recommend.** Put the existing sample-aware first mint before `dotnet aspire run`. If a newly created key is missing, restart the API once. Keep any script hint on stderr so token capture still works. **Design.** Unchanged local JWT decision in `design-api-pipeline.md:58`. **Prove.** Use an isolated fresh profile, verify a protected request after mint-first, then try the reverse order and restart. Check sample and no-sample README snapshots.

### 10b. SQL container fan-out

**Follow-up.** [Local benchmark results and reproduction steps](ridgeline-sql-benchmark.md).

**Confirmed by construction · should / S for guidance, could / L for sharing.** `tests/Starter.Testing/SqlServerFixture.cs:7–13,27–41` and `tests/Starter.TestAppHost/TestAppHost.cs:10` start one engine per assembly. `templates/module/tests/Modules/ModuleName/Starter.ModuleName.IntegrationTests/ModuleNameApi.cs:13–20` owns the fixture. Ten assemblies mean ten starts over a run. Peak concurrency and the reported 45 seconds depend on runner and hardware.

**Recommend.** Document [`dotnet test --max-parallel-test-modules 2`](https://learn.microsoft.com/dotnet/core/tools/dotnet-test-mtp) as an example for constrained machines. Measure before setting CI defaults. Only if needed, prototype a run-owned SQL AppHost with a unique database per assembly and cleanup on cancellation. A static singleton cannot span test processes. **Design.** Throttling fits `design-testing.md:54,151`. Sharing revises that isolation decision and S08 (`decisions.md:180`). Keep the broker sidecar separate. **Prove.** Compare elapsed time, peak memory, startup retries and isolation across 2 and 10 modules, including concurrent runs and an interrupted run.

### 10c. Missing layout document

**Confirmed · should / S.** `src/Modules/README.md:3–13` mentions a source-only design file. Replace the parenthesis with a relative [link to the generated README](../../template/content/boring/README.md#add-a-module) using `../../README.md#add-a-module` from the module folder. Keep the local layout explanation. **Design.** Preserves `design-template.md:38–49`. **Prove.** Check that the target and heading exist in default and minimal generated output and update snapshots.

### 10d. Repetitive command handlers

**Confirmed pattern, savings application-specific · could / S.** `src/Modules/Orders/Starter.Orders/Features/CancelOrder/CancelOrderHandler.cs:16–34` uses the primitives in `src/BuildingBlocks/Starter.Modularity/Concurrency.cs:56–59,83–100`. Ridgeline's `QuoteResponse.cs:52–59` and `AddQuoteLine.cs:26–37` demonstrate reuse.

**Recommend.** Show a module-local `LoadForChangeAsync(id, ifMatch, ct)` returning a union of tracked aggregate, missing and stale. Keep query filters, includes and authorization local. Check `Matches` before behavior, set `UseExpectedVersion` and still handle a save-time race via `TrySaveChangesAsync`. Revisit a generic helper only after two different aggregates share the same semantics. **Design.** Fits `design-solution-layout.md:121–144`. **Prove.** Exercise 404, 428, stale 412, concurrent update between load and save, success and absence of duplicate side effects.

### 10e. Nested POST and If-Match

**Confirmed, with a naming caveat · should / S.** `tests/Starter.ArchitectureTests/EndpointRuleTests.cs:75–95,190–192` identifies `id` case-insensitively or an ordinal `Id` suffix. POST without such a parameter requires an idempotency key. A method set without GET and with such a parameter requires If-Match. The rule infers intent from the route.

**Recommend.** Add paired examples to the generated endpoint conventions. `POST /quotes` creates with a key. `POST /quotes/{id}/lines` changes the quote and needs its current ETag, returning 428 if absent and 412 if stale. Document when a team might additionally require a key for replay. **Design.** Retain `design-api-pipeline.md:117–138` and `design-testing.md:102–103`. An exemption for child creates would require a new rule. **Prove.** Extend `eng/negative-checks.cs:145` with a nested POST using only a key, then test the corrected route and OpenAPI header.

## Environment and first run

### E1. Windows and WSLc

**Owner correction confirmed · should / S.** Root `AGENTS.md:33–34`, `docs/getting-started.md:6` and generated `README.md:7–8` give generic OCI guidance. WSLc is installed here (`wslc.exe` 5.0.1.1). A Windows Aspire process need not reach a Docker daemon inside Ubuntu.

**Recommend.** Add a Windows line in the generated prerequisites and root workstation notes. Use `aspire doctor` and, if needed, `$env:ASPIRE_CONTAINER_RUNTIME = 'wslc'` in PowerShell before `dotnet aspire run`. [Aspire prerequisites](https://aspire.dev/get-started/prerequisites/) distinguish Windows WSLc from Aspire running inside Linux, where the trial's Docker Engine remains appropriate. WSLc has publishing limitations. **Design.** No change to Aspire orchestration in `design-testing.md:17` and the README scope in `design-template.md:102`. **Prove.** Check runtime selection, SQL, broker and a module test from Windows, with a Linux Docker smoke run as a separate path. Tool presence alone does not prove the whole emulator stack works.

### E2. Certificate trust appeared stuck

**Original diagnosis withdrawn · should / S.** The owner confirmed a pending Windows dialog, since accepted (`docs/trials/ridgeline-lob-trial.md:195–203`). `README.md:25–32` starts the CLI and `src/Hosts/Starter.AppHost/Properties/launchSettings.json:4–14` uses HTTPS. [The SDK also requests Windows trust from WSL](https://learn.microsoft.com/en-us/dotnet/core/tools/dotnet-dev-certs).

**Recommend.** In first-run troubleshooting, run `dotnet dev-certs https --trust` interactively, look for the Windows dialog, then verify with `dotnet dev-certs https --check --trust` and retry the normal CLI. Investigate Linux tools only for remaining trust errors. Drop the direct-DLL/unsecured workaround and CLI bug claim from guidance. **Design.** No change to the local run path in `design-template.md:101–102`. **Prove.** Walk through on a fresh interactive WSL profile and verify the dashboard and API over HTTPS.

### E3. OpenSSL certificate lookup

**Confirmed for affected Linux clients · should / S.** `README.md:7–8,25–32` omits trust setup. [Aspire's certificate guide](https://aspire.dev/app-host/certificate-configuration/) distinguishes system roots and the development certificate directory. A browser trust prompt and command-line OpenSSL lookup are separate issues.

**Recommend.** For Linux clients that cannot verify local HTTPS, show `export SSL_CERT_DIR="${SSL_CERT_DIR:-/usr/lib/ssl/certs}:$HOME/.aspnet/dev-certs/trust"` using the distribution's system path. Preserve existing roots and restart affected processes. **Design.** No deployment or trust-policy change. **Prove.** From that shell verify the HTTPS API returns its expected HTTP status and a public HTTPS request still validates, without insecure flags.

## Priority across the trial

Must means fix before recommending the workflow to another team. Should means the next template pass. Could means wait for evidence of repeated need. S is a focused change, M spans projects or test layers, L changes infrastructure ownership. The two parts of finding 5 are shown separately because they can ship independently.

| Priority | Item | Size | First deliverable and reason |
|---|---|---|---|
| Must | 6 · Example migration removal | S | Safe EF instructions prevent a broken fresh install or unintended rollback. |
| Must | 3 · Job cache | S | Fix a runtime-only failure for shared cached services. |
| Must | 5a · Module doubles | S | Make outage behavior deterministic in SQL-backed tests. |
| Must | 2 · Resilience | S | Protect request deadlines and the existing smoke override. |
| Must | 9 · Secret guidance | S | Stop plaintext shortcuts before the first paid integration. |
| Should | 1 · External declarations | M | Remove repeated host edits while keeping caller selection explicit. |
| Should | 5b · System stubs | M | Turn the manual cross-module path into a repeatable test. |
| Should | 4 · Expected 503 | S | Consolidate two mappings and guarantee retry behavior. |
| Should | 9 · Opt-in vault integration | M | Prove startup, identity scope and rotation when a key is needed. |
| Should | 8 · Topic and registry | S | Reuse actual publisher metadata and remove literal topic strings. |
| Should | 7 · Route samples | S | Keep constrained endpoints inside the authorization matrix. |
| Should | 10a · First token | S | Avoid a confusing first-run 401. |
| Should | E1 · Windows runtime | S | Expose the supported Windows path. |
| Should | E2 · Interactive trust | S | Avoid mistaking a waiting prompt for a deadlock. |
| Should | E3 · OpenSSL | S | Keep local and public TLS verification working. |
| Should | 10e · Nested POST | S | Explain which aggregate version protects the change. |
| Should | 10c · Layout reference | S | Make generated instructions self-contained. |
| Should | 10b · SQL concurrency limit | S | Give small machines a supported resource control. |
| Could | 10d · Command helper | S | Demonstrate local reuse before freezing a generic API. |
| Could | 10b · Shared SQL lifecycle | L | Require measurements before trading assembly isolation for speed. |

## What to combine

1. **One external service example for items 1–5 and 9.** The declaration owns names and consumers. AppHost owns deployment wiring and identities. The module owns typed clients, validated budgets, caching and outage policy. Tests own replacement URLs and fakes. Keeping these responsibilities separate lets cache and fixture fixes ship before any new module surface.
2. **One generated verification case for items 1, 3, 5, 8 and 9.** Extend the existing Orders → Billing case with a stub-backed lookup and one module job. Keep the no-sample `modules` case and minimal switch snapshots as controls. Run `dotnet eng/verify-template.cs -- modules orders-modules minimal` and the TemplateVerifier suite, then the infrastructure checks on the changed case. Keep fixtures and tooling in C#. Document adoption and any required migration in the root changelog.
3. **One first-run and module-authoring pass.** Bundle items 6, 10a–c, 10e and E1–E3 in the generated README, linked from `src/Modules/README.md`. Verify the actual packed output, including the no-sample branch. Keep workstation-specific details in root guidance.

## What the report missed

- **Job coverage differs by test.** `tests/Starter.ArchitectureTests/ConventionRuleTests.cs:76–83` enumerates all jobs, but `ConfigurationRuleTests.cs:97–110` hard-codes three built-ins for Dev/Prod validation. Generate those rows from `PlatformJobs.Compose` for module jobs too, supplying required arguments as `TestHosts.cs:38–43` already does for manual jobs. Add a failing case with a missing job-only setting. This strengthens item 3.
- **A five-second pipeline is only one part of the request.** Sequential calls, response-body reads and writes can outlast the 60-second lease (`src/BuildingBlocks/Starter.Modularity/Idempotency/IdempotencyEndpoints.cs:23`). Propagate an operation deadline and caller cancellation through all work. The [standard retry policy](https://learn.microsoft.com/en-us/dotnet/core/resilience/http-resilience) covers unsafe methods by default. Before adding a paid write API, test that a lost response cannot duplicate a vendor operation. A local idempotency key alone gives no upstream guarantee.
- **Cache only deliberate outcomes.** An unavailable result returned as a normal union value can accidentally live for the full forecast TTL. Test failure then recovery on the same key, separate tenants and units where relevant, and concurrent reads. Keep stale-data policy explicit. The weather fallback must not mask a recovered provider.
- **Review outbound telemetry with synthetic data.** `src/Hosts/Starter.ServiceDefaults/Extensions.cs:45–67` enables redaction and HTTP instrumentation. `design-observability.md:71` describes classified property redaction. Neither is proof that raw provider URLs, exception details or custom tags are safe. Test that synthetic addresses, coordinates and keys stay out of exported logs, traces and snapshots. Keep metric dimensions to provider and outcome.
