# Trial: building a line-of-business app on the template (Ridgeline)

**Date:** 2026-12-12. **Template:** `Boring.Templates` 0.1.0-dev at `e2ab497`, packed and installed as a package.
**Scope:** local only (no Azure). The app is in WSL at `~/src/Ridgeline`, a git repo with 4 commits.

## What was built

*Ridgeline* is back-office software for a roofing and exteriors contractor. It has two modules, created with
`boring-module --with-example` and then rewritten:

| Module | What it does | Third-party API |
|---|---|---|
| **Quoting** | Drafts a quote for a customer's site, prices it line by line (VAT 15%), sends it with a validity period, then records acceptance or decline. A daily job expires lapsed quotes. Acceptance publishes `QuoteAcceptedV1`, which carries town, coordinates and crew-days, but not the street or the customer. | Open-Meteo **geocoding** (town → lat/long) when a quote is drafted |
| **Scheduling** | Consumes `QuoteAcceptedV1` into a work order and keeps a list of crews. Booking a crew from a start date skips weekends and public holidays, refuses double bookings, and refuses unsafe roofing weather (rain probability × amount, gusts) unless the risk is accepted, which is audited. A daily weather-watch job flags booked jobs whose forecast turns bad and publishes `WorkOrderWeatherAtRiskV1`. | **Nager.Date** public holidays; Open-Meteo **forecast** (16 days) |

The outage policy is part of the domain:
- If geocoding is down, drafting a quote returns 503.
- If the holiday calendar is down, booking returns 503, because the end date could be wrong.
- If the forecast is down, the booking stands with weather `Unchecked`, and the watch job checks again later.

All three clients are typed `HttpClient`s with HybridCache: a week for geocoding, a day for holidays, an hour for
forecasts. Each has a 5 s resilience budget, because a user is waiting on the request.

**Size:** about 2,500 lines of module code (migrations excluded) and about 1,200 lines of module tests.
**Tests:** 211 in total, all passing: unit, architecture, contract, two module integration suites and the system tests.
The two module integration suites have 17 tests each.

**Live run (real APIs, real Service Bus emulator):**
- Quote → accept → work order appeared about 4 s later, through the outbox, Service Bus and the Worker.
- A booking from Mon 14 Dec in Stellenbosch skipped the Day of Reconciliation (16 Dec).
- It was refused for real 55 km/h gusts forecast on 17 Dec, then accepted with the risk.
- A rebooking from 23 Dec ended on 28 Dec, skipping 25–27 Dec.
- Both module jobs ran from the CLI (`aspire resource <job> start`) and called the real API from the job host.

## Verdict

The template is a strong base for the *inside* of a module. Messaging, the outbox and inbox, audit, idempotency,
If-Match, problem details and the architecture rules all worked first time and caught real mistakes. I never had to
think about how an event reaches another module. What it lacks is any story for the *outside*: a dependency on a
third-party HTTP API touches AppHost wiring, resilience, caching, secrets, tests and job hosting, and the template has
no seam or recipe for any of these. Every gap below except the last group is on that path.

## What worked well

- **The module template.** `boring-module` produced a building, tested module in seconds. The printed catalog line and
  the failing architecture test ("add the line") make registration hard to forget.
- **Cross-module messaging.** I declared a publication, added a subscription on `quoting` and wrote an outbox
  publisher, and the event flowed end to end with no infrastructure code. The inbox handled redelivery (verified by a
  test that dispatches the same message twice).
- **The guard rails taught the conventions.** Four of them fired during the build:
  - If-Match on every state change;
  - an Idempotency-Key on every create;
  - versioned events kept in `.Contracts`;
  - `TimeProvider` instead of `DateTime.UtcNow`, banned in tests too.

  Each failure named the fix.
- **Contract snapshots.** The OpenAPI document and the JSON Schema of each event are reviewable artifacts.
  `UPDATE_SNAPSHOTS=1` is easy.
- **Audit for free.** `AuditAction`/`AuditReason` on domain events gave a usable audit trail. "Scheduled despite a weather
  risk" is in it with no extra code.
- **Service defaults.** OpenTelemetry instrumentation covers outbound third-party calls. In the dashboard they show as
  `HttpClient.open-meteo-forecast` spans and log lines, including in job hosts.
- **Unions for expected failures.** C# 15 unions made the outage policies explicit: `GeocodeResult(GeocodedPlace, PlaceNotFound, GeocodingUnavailable)`.

## Gaps and friction, by impact

### 1. No seam for a third-party HTTP dependency (high)

- **What happened:** The Aspire way is `builder.AddExternalService("open-meteo", url)` plus `.WithReference(...)` on
  every app and job that calls it, with the client using `https://open-meteo`. Modules can't contribute AppHost
  resources. `AddCompute` (`Infrastructure/Compute.cs`) creates the API and Worker internally. `AddJobs`
  (`Infrastructure/Jobs.cs`) creates every job from `JobDescription`, whose `JobAccess` is a closed enum (Database,
  ServiceBus, …). The weather-watch job could not be given the reference without editing two template-owned AppHost
  files, which a future upgrade would then have to merge.
- **What I did:** Each module has options with a default base address (`Scheduling:ForecastBaseAddress`, …). It works,
  but the dependency is invisible in the dashboard and the deployment model.
- **Suggested change:** A module-level declaration of external services, in the spirit of `MessagingDescription`, for
  example `IModule.ExternalServices => [ExternalService.Http("open-meteo", "https://api.open-meteo.com")]`. The AppHost
  would loop over it to `AddExternalService` and reference it from the API, the Worker and any job that declares
  `JobAccess.External("open-meteo")`. A sample client (typed `HttpClient`, options, outage result, test double) in the
  Orders sample or the `--with-example` output.

### 2. Per-client resilience fights the defaults (high)

- **What happened:** ServiceDefaults add `AddStandardResilienceHandler()` to every client: 30 s total, 3 retries. That
  is wrong for a request a user waits on. The documented override, `RemoveAllResilienceHandlers()`, is
  `[Experimental]` EXTEXP0001 and fails the warnings-as-errors build. The README notes EXTEXP0001 only for binding
  options.
- **What I did:** The default handler's options are named `"{clientName}-standard"`
  (`PipelineNameHelper.GetName(builder.Name, "standard")` in dotnet/extensions), so
  `services.AddOptions<HttpStandardResilienceOptions>("open-meteo-forecast-standard").Configure(...)` tunes it without
  experimental APIs. It works, and the start-up validators check the budget, but it relies on an undocumented naming
  convention.
- **Suggested change:** Document this recipe in the README's resilience paragraph. Or add a small helper in
  ServiceDefaults, `ConfigureStandardResilience(this IServiceCollection, string clientName, Action<HttpStandardResilienceOptions>)`,
  so the name is in one place.

### 3. Job hosts don't get HybridCache (medium)

- **What happened:** The README says handlers cache with HybridCache, and the API and Worker register it
  (`ApiPlatform.AddApplicationCache`, `WorkerHost`). `WorkerJobs.CreateBuilder` doesn't. A module service that caches
  and is shared with a job fails DI only in the job, which a test catches only if it runs the job host.
- **What I did:** The module calls `AddHybridCache()` itself.
- **Suggested change:** Call `AddApplicationCache()` in `WorkerJobs.CreateBuilder`. Or add a composition rule ("every
  service a job resolves is registered in the job host"), like the options rule.

### 4. No error type for an unavailable dependency (medium)

- **What happened:** `SharedKernel` has NotFound, Conflict, RuleBroken, Forbidden and PreconditionFailed. There's no 503
  for "a dependency is down; retry later", and `ProblemMappings.Problem` (status, title, detail, code) is `internal`.
  Both modules wrote the same `UpstreamProblems.Unavailable` helper with `TypedResults.Problem` and a `Retry-After`
  header. Idempotency already does the right thing: 5xx responses aren't stored, so a retry with the same key works.
- **Suggested change:** Add `UnavailableError(Code, Detail, RetryAfter?)` with its `ToProblem()` mapping, or make
  `Problem` public.

### 5. Module test fixtures can't take test doubles (medium)

- **What happened:** `ModuleApiFixture.StartAsync` hard-codes `new ApiFactory(Sql.Settings)`. `ApiFactory` isn't sealed,
  but there was no way to pass a subclass that calls `ConfigureTestServices` to swap the geocoder for a fake.
- **What I did:** Added an optional `Func<IReadOnlyDictionary<string, string?>, ApiFactory> createApi` parameter, a
  9-line edit to a template-owned file.
- **Suggested change:** Ship that parameter, or a `ConfigureTestServices` hook on `ModuleApiFixture`.
- **Related, system tests:** System tests run the real AppHost, so a cross-module flow that touches a third-party API
  can only stub it by changing the AppHost's configuration (which conflicts with gap 1). I didn't write a quote → work
  order system test for that reason, and verified the flow by hand with `scripts/e2e-flow.sh`.

### 6. Removing the `--with-example` feature corrupts the next migration (medium)

- **What happened:** The natural workflow is to generate with `--with-example`, learn from it, then delete it. If you
  delete the `Add<Module>Items` migration files, the model snapshot still has `Items`. The next
  `dotnet ef migrations add` then scaffolds a `DropTable("Items")` for a table that never existed, which fails at
  migrate time. EF only says "may result in the loss of data".
- **Fix:** Run `dotnet ef migrations remove --force` (twice: the new migration, then the example's), which also reverts
  the snapshot.
- **Suggested change:** A sentence in the README's "Add a module" section, or a way for `boring-module` to drop the
  example.

### 7. The authorization matrix can't sample constrained route parameters (low)

- **What happened:** `AuthorizationMatrix.ValueFor` tries a fixed list (`guid, 1, 7, 1000000, true, 2026-01-01, a`).
  `/calendar/{countryCode:length(2)}/{year:int:range(2000,2100)}` matches none of them, so the matrix test throws "give
  it a value the matrix can use", but there's no way to give one.
- **What I did:** Added `"zz"` and `"2030"` to the list in the template-owned file.
- **Suggested change:** Let an endpoint carry sample route values in metadata, or let the matrix take an override map.

### 8. Cross-module consumers need the publisher's topic in module tests (low)

- **What happened:** The integration test for `QuoteAcceptedConsumer` builds an `IntegrationEventRegistry` from the
  Scheduling module alone. Registration then fails: "subscription 'quoting/scheduling' on an unknown topic". The topic
  name `"quoting"` is also a magic string in Scheduling's `SubscriptionDescription`, because
  `QuotingDbContext.Schema` is internal.
- **What I did:** The test declares a stand-in
  `MessagingDescription("quoting", [PublishedIntegrationEvent.For(...QuoteAcceptedV1)], [])` from the contracts.
- **Suggested change:** Expose each module's topic name in its `.Contracts` (`QuotingTopic.Name`). Add a
  `ModuleApiFixture`/testing helper that builds a registry from the module plus the topics its subscriptions reference.

### 9. No recipe for a third-party secret (medium for paid APIs)

- **What happened:** Open-Meteo and Nager.Date need no key, but a commercial Open-Meteo plan does. The decision is "Key
  Vault only when a third-party secret appears" (`decisions.md`). Key Vault is provisioned and referenced from the apps,
  but no app code reads it: there's no configuration provider and no `SecretClient` package. There's also no guidance
  for the local equivalent: user secrets per host, or shared across the API, Worker and jobs. The first team with a
  paid API has to design this.
- **Suggested change:** A short README recipe:
  - locally, an Aspire parameter marked `secret: true`, set in AppHost user secrets and passed as an environment
    variable;
  - in Azure, a Key Vault secret reference on the Container App, or `AddAzureKeyVaultSecrets`.

  Name which one the design prefers.

### 10. Smaller notes

- **Dev tokens must be minted before the first run.** On a fresh machine, if the app starts before
  `scripts/dev-token.cs` has ever run, every token fails with `invalid_token: The signature key was not found`: the API
  reads the user-jwts signing key at start-up. Restarting fixes it. The README's "Run locally" should say "mint a token
  first", or the script should say "restart the API if it's running".
- **Each module integration project starts its own SQL Server container.** That's about 45 s each, in parallel; with
  10 modules that's 10 containers. It's fine at 2 modules, but it's the first thing to hurt at scale. A shared
  container across test assemblies (one database per module) would scale better.
- **`src/Modules/README.md` references `design-solution-layout.md`,** which doesn't exist in a generated repo.
- **Command endpoint boilerplate.** Every If-Match command repeats load → `Matches` → `UseExpectedVersion` → act →
  `TrySaveChangesAsync`. I wrote a module-local `LoadForChangeAsync`. A generic helper in Modularity would remove about
  15 lines per command.
- **The rule requiring If-Match on every non-GET with an id** made `POST /quotes/{id}/lines` need an ETag. That's
  defensible for adding to an aggregate, but it's worth stating in the endpoint conventions, since some teams would
  expect sub-resource creates to be idempotency-keyed instead.

## Environment issues (not the template, but a new developer would hit them)

- **Docker in WSL only.** Docker Desktop is gone on this workstation, and Docker Engine runs only inside WSL Ubuntu.
  Aspire on Windows can't reach it, so the whole trial ran in WSL, with a user-local .NET 11 SDK. The template's
  prerequisites say "Docker, or another OCI runtime" and don't mention this setup.
  *Owner note:* Aspire supports WSL containers (WSLc) as a container runtime, and WSLc is installed on this
  workstation, so the trial could have run on Windows. README.md or AGENTS.md should point to that option.
- **`aspire run` hangs at "Trusting certificates…" on WSL Ubuntu without `certutil`** (libnss3-tools). It reports
  `PartiallyFailedToTrustTheCertificate` and never continues. `dotnet run` on the AppHost also hangs, because in
  Aspire 17 it delegates to `aspire run`. The workaround was to run the built `Ridgeline.AppHost.dll` directly with the
  launch profile's environment variables; `aspire ps`, `aspire resource … start` and `aspire logs` still work against
  it. Worth a line in the generated README's troubleshooting ("on Linux install libnss3-tools"), and probably an Aspire
  CLI bug report.
  *Owner note:* the hang was in fact a certificate trust prompt on the Windows desktop that went unnoticed while the
  owner was away; it has since been accepted. The finding is really "trust waits silently on an interactive prompt",
  not a hard failure.
- `SSL_CERT_DIR` must include `~/.aspnet/dev-certs/trust` on Linux (Aspire docs).

## Reproduce

In WSL:

```bash
export DOTNET_ROOT=$HOME/.dotnet PATH=$HOME/.dotnet:$HOME/.dotnet/tools:$PATH
cd ~/src/Ridgeline
dotnet test                                   # 211 tests, ~2 min, needs Docker
dotnet scripts/dev-token.cs -- --scope Quoting.Write   # once, before the first run
dotnet build src/Hosts/Ridgeline.AppHost && \
  ASPNETCORE_ENVIRONMENT=Development DOTNET_ENVIRONMENT=Development ASPNETCORE_URLS=http://localhost:15180 \
  ASPIRE_DASHBOARD_OTLP_ENDPOINT_URL=http://localhost:19180 ASPIRE_RESOURCE_SERVICE_ENDPOINT_URL=http://localhost:20180 \
  ASPIRE_ALLOW_UNSECURED_TRANSPORT=true dotnet src/Hosts/Ridgeline.AppHost/bin/Debug/net11.0/Ridgeline.AppHost.dll
API=http://localhost:5080 bash scripts/e2e-flow.sh   # needs jq
```
