# Boring .NET Starter

A `dotnet new` template for a "boring" modern .NET solution. Its components are mainstream, well documented and supported by Microsoft:

- **One API and one Worker**, structured as a modular monolith. Module boundaries are enforced by tests, so the solution can grow into a large domain without becoming a tangle.
- **Microsoft libraries and patterns first.** Free open-source packages only where Microsoft has no equivalent, and no commercially licensed packages.
- **Azure only, through Aspire.** One AppHost runs the solution locally and describes its Azure infrastructure. `aspire deploy` ships it to Azure Container Apps.
- **Production shape from day one.** Private networking, managed identity everywhere, no secrets, alerts and an audit trail. Dev mirrors prod and saves money only on SKUs.

> **Status: in development.** The template builds and its tests pass for every switch combination. It isn't published to NuGet yet, and some Azure features are still being built. The table below shows what's done.

```
dotnet new install ./template/content/boring
dotnet new boring -n Acme.Shop
```

See [Getting started](docs/getting-started.md) for the switches and what to do next.

## Features

| Area | Feature | Implemented |
|---|---|---|
| Architecture | Modular monolith: one API and one Worker, two projects per module, cross-module references fail the build | Yes |
| | Expected failures as C# 15 unions with exhaustive switches; no Result or mediator library | Yes |
| | Orders sample module (`--sample-module`) | Yes, including [shared ETag checks for order changes](template/content/boring/src/Modules/Orders/Starter.Orders/Persistence/OrdersDbContext.cs) |
| | One explicit module catalog (`ModuleCatalog.All`) that every host and the AppHost loop over | Yes |
| | `boring-module` item template that adds a module with names baked in | Yes |
| | Template provenance in every generated repo (`.boring.json`: template version, commit, name and switches) and every added module (`.boring-module.json`) | Yes |
| | `CHANGELOG.md` with breaking changes and migration recipes for generated projects | Yes |
| API | Minimal APIs, URL-segment versioning (Asp.Versioning), OpenAPI 3.2 and Scalar | Yes |
| | Microsoft Entra ID: scopes for users, app roles for services, app registrations as Bicep, local tokens from `dev-token.cs` | Yes |
| | One explicit authorization policy per endpoint; user roles on top of a permission (audit endpoints require `<Module>.Auditor`); test callers with any claims | Yes |
| | Hooks for a second token issuer and a docs sign-in authority; pre-authorized clients with their own scopes; strict JSON numbers | Yes |
| | `Idempotency-Key` on create requests, ETag and `If-Match` concurrency, rate limiting, request timeouts, ProblemDetails | Yes |
| | OpenAPI document and integration-event schemas committed, CI fails on drift or a breaking event change | Yes |
| Data and messaging | Azure SQL through EF Core, one schema per module; migrations run as a job before new revisions go live | Yes |
| | Azure Service Bus with a transactional outbox and inbox, one topic per module, opt-in ordering through sessions | Yes |
| | Delayed redelivery of failing messages before they dead-letter, outbox rows checked when written, relay backoff | Yes |
| | HybridCache in memory for the API, Worker and module jobs (a Redis L2 is a documented add-on) | Yes |
| | Module-declared HTTP dependencies, per-client resilience, expected 503s and loopback system test stubs | Yes |
| | Key Vault references and read access for declared third-party secret consumers | Yes |
| | Long-running workflows on Durable Task Scheduler (`--workflows`) | Yes |
| | Scheduled and manual jobs: outbox and idempotency cleanup, dead-letter replay, audit retention and erasure | Yes |
| | KEDA scaling of the Worker on Service Bus | Yes |
| Configuration | Validated settings: host settings per host, shared settings forwarded by the AppHost to every app and job | Yes |
| | Feature flags on Microsoft.FeatureManagement and App Configuration; the build fails once a flag passes its removal date | Yes |
| | Runtime settings people change without a deploy; an invalid edit keeps the last valid value (sample: Orders' free-delivery threshold) | Yes |
| Audit | Business audit trail written in the same transaction, insert-only for the apps, sensitive values never stored | Yes |
| Observability | OpenTelemetry to the Aspire dashboard locally and to Application Insights in Azure; caller identity on telemetry; log redaction | Yes |
| | Ten alerts as code, each with a runbook entry | Yes |
| | Azure Monitor dashboards with Grafana, as code | Partly: deployed in phase 8 and every panel query returns data; visual rendering not yet checked |
| Azure | Container Apps (workload profiles) in a VNet with private endpoints, the same topology in dev and prod | Yes |
| | Zone redundancy in prod | Yes |
| | Chiseled, non-root container images from SDK container publishing | Yes |
| | `bootstrap.cs` and `teardown.cs`: deploy identity with an OIDC federated credential, constrained RBAC, idempotent, `--what-if` | Yes |
| CI/CD | GitHub Actions (`--ci github`): build and test on PRs, deploy dev from `main`, prod after approval | Yes: dev and reviewer-gated prod deployed to Azure in phase 8 |
| | PSRule for Azure on the generated infrastructure, blocking | Yes |
| | Smoke tests in the environment after each deploy and every 5 minutes | Yes |
| | Dependabot, CodeQL and code coverage | Yes |
| Engineering | Central Package Management, lock files, package source mapping, warnings as errors, pinned .NET tools | Yes |
| | MSTest 4 with a real SQL engine (the Azure SQL Database container) and the Service Bus emulator through Aspire, plus architecture tests | Yes |
| | Template verification across every switch combination: snapshots, builds and tests, added modules, PSRule and actionlint | Yes |

Each feature's design is in [docs/design/decisions.md](docs/design/decisions.md).

## Documentation

- [Getting started](docs/getting-started.md): install the template, create a solution, the switches.
- [Developing the template](docs/developing.md): repository layout, verification, build phases and spikes.
- [Design decisions](docs/design/decisions.md): every decision, default and research finding, with links to one design doc per area.
- [Build notes](docs/build/): what each build phase delivered and what it deferred.
- [Spike plan](docs/spikes/spike-plan.md): the spikes that test the design's assumptions, with their results.

## License

[MIT](LICENSE).
