# Boring .NET Starter documentation

[Run your first solution](getting-started/quickstart.md), [place an order](getting-started/first-order.md) and [follow the request through the code](getting-started/explore.md). If you're evaluating the template, start with [who it suits](getting-started/introduction.md).

## Using the template

- [Template options](reference/template-options.md) lists the switches and their defaults.
- [Build an Inventory module](tutorials/inventory.md) and trace a stock update from the API to the Worker.
- [Practical guides](guides/README.md) cover everyday development, testing, deployment and operations.
- [Upgrade a solution](guides/upgrade.md) explains how to apply [migration notes](../CHANGELOG.md).
- Your generated README contains commands for your selected options. Its local `docs/` directory contains operational runbooks, data handling and external service guidance.

## How it works

Start with the [architecture overview](concepts/overview.md). In code examples, replace the `Starter` prefix with your solution name, such as `Acme.Shop`.

| Understand the design | Look up the details |
| --- | --- |
| [Modules and boundaries](concepts/modules.md) | [Solution structure](reference/solution-structure.md), [dependency rules](reference/dependencies.md), [module template](reference/module-template.md) |
| [Request lifecycle](concepts/api-lifecycle.md), [expected failures](concepts/failures.md) | [API conventions and errors](reference/api.md) |
| [Identity and access](concepts/identity.md) | [Permissions and roles](reference/permissions.md), [Entra registrations](reference/entra.md) |
| [Data ownership](concepts/data.md), [business audit trail](concepts/audit.md) | [Audit entries and retention](reference/audit.md) |
| [Reliable messaging](concepts/reliable-messaging.md), [workflows](concepts/workflows.md), [jobs](concepts/jobs.md) | [Messaging topology](reference/messaging.md), [retries and dead letters](reference/delivery.md) |
| [Configuration](concepts/configuration.md) | [Sources and precedence](reference/configuration.md), [feature flags](reference/feature-flags.md), [runtime settings](reference/runtime-settings.md) |
| [Azure infrastructure](concepts/azure.md) | [Environment defaults](reference/environments.md), [deployment](reference/deployment.md), [scripts](reference/scripts.md) |
| [Observability](concepts/observability.md) | [Telemetry](reference/telemetry.md), [alerts and dashboards](reference/alerts.md) |
| [Testing strategy](concepts/testing.md) | [Test projects](reference/tests.md), [architecture tests](reference/architecture-tests.md), [contracts and CI](reference/verification.md) |

## Why it works that way

Check [decisions and defaults](reference/defaults.md) for current behaviour and [platform constraints](reference/platform.md) for tooling limitations. The [architecture decision records](adr/README.md) explain alternatives and evidence.

## Working on the template

See the repository's [contributing guide](contributing.md), [known gaps](known-gaps.md) and [generated repository files](reference/repository.md).
