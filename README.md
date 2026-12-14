# Boring .NET Starter

A `dotnet new` template for a "boring" modern .NET solution. Its components are mainstream, well documented and supported by Microsoft:

- **One API and one Worker**, structured as a modular monolith. Module boundaries are enforced by tests, so the solution can grow into a large domain without becoming a tangle.
- **Microsoft libraries and patterns first.** Free open-source packages only where Microsoft has no equivalent, and no commercially licensed packages.
- **Azure only, through Aspire.** One AppHost runs the solution locally and describes its Azure infrastructure. `aspire deploy` ships it to Azure Container Apps.
- **Production shape from day one.** Private networking, managed identity everywhere, no secrets, alerts and an audit trail. Dev mirrors prod and saves money only on SKUs.

> **Status: feature complete, pre-release.** The template builds and its tests pass with its default switches, with each switch turned off on its own and with all of them off, and a generated solution has been deployed end to end to Azure, in dev and in reviewer-gated prod. It isn't published to NuGet yet. Open items are listed in [Known gaps](docs/known-gaps.md).

```
dotnet new install ./template/content/boring
dotnet new boring -n Acme.Shop
```

See [Getting started](docs/getting-started.md) for the switches and what to do next.

## Features

| Area | Feature |
|---|---|
| Architecture | Modular monolith: one API and one Worker, two projects per module, cross-module references fail the build |
| | Expected failures as C# 15 unions with exhaustive switches; no Result or mediator library |
| | Orders sample module (`--sample-module`) |
| | One explicit module catalog (`ModuleCatalog.All`) that every host and the AppHost loop over |
| | `boring-module` item template that adds a module with names baked in |
| | Template provenance in every generated repo (`.boring.json`: template version, commit, name and switches) and every added module (`.boring-module.json`) |
| | `CHANGELOG.md` with breaking changes and migration recipes for generated projects |
| API | Minimal APIs, URL-segment versioning (Asp.Versioning), OpenAPI 3.2 and Scalar |
| | Microsoft Entra ID: scopes for users, app roles for services, app registrations as Bicep, local tokens from `dev-token.cs` |
| | One explicit authorization policy per endpoint; user roles on top of a permission (audit endpoints require `<Module>.Auditor`); test callers with any claims |
| | Hooks for a second token issuer and a docs sign-in authority; pre-authorized clients with their own scopes; strict JSON numbers |
| | `Idempotency-Key` on create requests, ETag and `If-Match` concurrency, rate limiting, request timeouts, ProblemDetails |
| | OpenAPI document and integration-event schemas committed; CI fails on drift or a breaking event change |
| Data and messaging | Azure SQL through EF Core, one schema per module; migrations run as a job before new revisions go live |
| | Azure Service Bus with a transactional outbox and inbox, one topic per module, opt-in ordering through sessions |
| | Delayed redelivery of failing messages before they dead-letter, outbox rows checked when written, relay backoff |
| | HybridCache in memory for the API, Worker and module jobs (a Redis L2 is a documented add-on) |
| | Module-declared HTTP dependencies, per-client resilience, expected 503s and loopback system test stubs |
| | Key Vault references and read access for declared third-party secret consumers |
| | Long-running workflows on Durable Task Scheduler (`--workflows`) |
| | Scheduled and manual jobs: outbox and idempotency cleanup, dead-letter replay, audit retention and erasure |
| | KEDA scaling of the Worker on Service Bus |
| Configuration | Validated settings: host settings per host, shared settings forwarded by the AppHost to every app and job |
| | Feature flags on Microsoft.FeatureManagement and App Configuration; the build fails once a flag passes its removal date |
| | Runtime settings people change without a deploy; an invalid edit keeps the last valid value (sample: Orders' free-delivery threshold) |
| Audit | Business audit trail written in the same transaction, insert-only for the apps, sensitive values never stored |
| Observability | OpenTelemetry to the Aspire dashboard locally and to Application Insights in Azure; caller identity on telemetry; log redaction |
| | Ten alerts as code, each with a runbook entry |
| | Azure Monitor dashboards with Grafana, as code (panel queries verified; [portal rendering not yet checked](docs/known-gaps.md)) |
| Azure | Container Apps (workload profiles) in a VNet with private endpoints, the same topology in dev and prod |
| | Zone redundancy in prod |
| | Chiseled, non-root container images from SDK container publishing |
| | `bootstrap.cs` and `teardown.cs`: deploy identity with an OIDC federated credential, constrained RBAC, idempotent, `--what-if` |
| CI/CD | GitHub Actions (`--ci github`): build and test on PRs, deploy dev from `main`, prod after approval |
| | PSRule for Azure on the generated infrastructure, blocking |
| | Smoke tests in the environment after each deploy and every 5 minutes |
| | Dependabot, CodeQL and code coverage |
| Engineering | Central Package Management, lock files, package source mapping, warnings as errors, pinned .NET tools |
| | MSTest 4 with a real SQL engine (the Azure SQL Database container) and the Service Bus emulator through Aspire, plus architecture tests |
| | Template verification of the default, each switch off and all switches off: snapshots, builds and tests, added modules, PSRule and actionlint |

## Documentation

The [documentation](docs/README.md) is organised as a manual:

- [Getting started](docs/getting-started.md): install the template, create a solution, the switches, upgrading.
- [Architecture overview](docs/concepts/overview.md): how the pieces fit together, with a [reference for defaults](docs/reference/defaults.md).
- [Architecture decision records](docs/adr/README.md): why each decision was made, and the evidence behind it.
- [Known gaps](docs/known-gaps.md): what isn't covered or verified yet.
- [Contributing](docs/contributing.md): working on the template and verifying a change.

## License

[MIT](LICENSE).
