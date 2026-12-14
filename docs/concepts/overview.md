# Architecture overview

A generated solution runs one HTTP API and one Worker. Both hosts load the same list of business modules. Aspire coordinates their dependencies locally and describes the Azure deployment.

Start with the [module boundaries](modules.md) or follow an [API request](api-lifecycle.md). For a compact list of choices, see [decisions and defaults](../reference/defaults.md). The [decision records](../adr/README.md) explain the alternatives and evidence.

## How the pieces fit together

The API saves each change in its module’s SQL schema. The Worker sends pending events to Service Bus and runs the consumers. If workflows are enabled, it also runs Durable Task orchestrations. Both hosts emit [telemetry](observability.md).

```mermaid Aspire coordinates two hosts. The API and Worker share SQL. Only the Worker connects to Service Bus and Durable Task.
flowchart TD
    A[Aspire AppHost] --> B[API]
    A --> C[Worker]
    B --> D[Azure SQL]
    C --> D
    C --> E[Service Bus]
    C --> F[Optional Durable Task]
```

## Where to look next

- [Data ownership](data.md) explains what commits together and how schema changes reach production.
- [Reliable messaging](reliable-messaging.md) follows events across module boundaries.
- [Configuration](configuration.md) distinguishes settings shipped with a release from values operators can change.
- [Azure infrastructure](azure.md) shows what changes when you deploy.
- [Testing strategy](testing.md) explains which boundaries the build enforces.

Examples use `Starter` for the template namespace. In a solution generated with `-n Acme.Shop`, look for `Acme.Shop` instead.

## Guiding rules

- Microsoft libraries and tools first. Free OSS is allowed where Microsoft has no equivalent. No commercially licensed packages (MediatR, AutoMapper, FluentAssertions, MassTransit).
- Use a Microsoft library's documented capabilities before writing our own (for example Microsoft.FeatureManagement). Custom code only fills documented gaps, and each architecture document lists the gaps it fills.
- Azure is the only deployment target. Follow Microsoft Learn guidance (Architecture Center, ASP.NET Core docs, the eShop reference app).
- Aspire wherever possible.
- Dev mirrors prod's topology. Dev saves money on SKUs, not on structure. Every dev/prod difference is listed and justified in [Environments](azure.md).
- Every rule in the architecture docs that can be checked automatically has a test or analyzer.
- The architecture isn't switchable. Template switches exist only for genuinely optional parts.
