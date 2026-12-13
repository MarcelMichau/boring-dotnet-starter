# Boring .NET Starter documentation

The manual for the `boring` template: what it generates, how that solution is built, why it's built that way, and how to work on the template itself.

## Using the template

- [Getting started](getting-started.md): prerequisites, installing the template, creating a solution, the switches, and upgrading a generated project.
- The generated solution's own README covers the local run, tests, adding a module, settings, and deploying to Azure. Its source is [template/content/boring/README.md](../template/content/boring/README.md), with operational guides in [template/content/boring/docs/](../template/content/boring/docs/): runbooks, data handling and external services.

## How it works

Start with the [architecture overview](architecture/overview.md): every decision and default on one page. Then read the area you need.

| Area | What it covers |
|---|---|
| [Solution layout](architecture/solution-layout.md) | Projects, module anatomy, dependency rules, failure handling, hosts and the AppHost |
| [Messaging](architecture/messaging.md) | Outbox → Service Bus → inbox, topology, ordering, failures, replay, long workflows |
| [API pipeline](architecture/api-pipeline.md) | Auth, Entra app registrations, versioning, OpenAPI, validation, errors, idempotency, concurrency |
| [Configuration](architecture/configuration.md) | Where settings live, environment names, feature flags, runtime settings, external services, secrets |
| [Environments](architecture/environments.md) | dev and prod, network topology, identity and access, sizing, CI/CD, migrations |
| [Observability](architecture/observability.md) | Traces, metrics, logs, alerts, dashboards, cost controls |
| [Audit](architecture/audit.md) | The business audit trail, retention and erasure |
| [Testing](architecture/testing.md) | Test layers, real dependencies, architecture and contract tests, infrastructure checks, CI |
| [Template](architecture/template.md) | Packaging, switches, the module template, setup scripts, template testing |

## Why it works that way

- [Architecture decision records](adr/README.md): one record per decision, with its context, alternatives, consequences and evidence. Decisions that were proven against real Azure or tooling before the template relied on them say so.
- [Known gaps](known-gaps.md): what isn't covered or verified yet, open questions, and simplification candidates.

## Working on the template

- [Contributing](contributing.md): repository layout, verification, recording changes, changing a decision, and working in Azure.
- [CHANGELOG.md](../CHANGELOG.md): changes a generated project may need to act on, with migration recipes.
