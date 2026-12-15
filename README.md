# Boring .NET Starter

Build a modular monolith with one HTTP API and one background Worker. Run the whole application locally with Aspire, then deploy it to Azure Container Apps. The template favours Microsoft libraries and uses architecture tests to keep business modules independent.

**Pre-release.** The template is feature complete and has been deployed to Azure in dev and prod. It is not yet published to NuGet. Review the [known gaps](docs/known-gaps.md) before adopting it.

[Documentation website](https://boringdotnetstarter.marcelmichau.dev/) · [Read on GitHub](docs/README.md)

## Get started

Install Git, the .NET 11 SDK and a container runtime. From your projects directory, run the following commands. The local walkthrough needs no Azure subscription or GitHub account.

```sh
git clone https://github.com/MarcelMichau/boring-dotnet-starter.git
dotnet new install ./boring-dotnet-starter/template/content/boring
dotnet new boring -n Acme.Shop -o Acme.Shop
cd Acme.Shop
dotnet scripts/restore-tools.cs
dotnet scripts/dev-token.cs -- --scope Orders.Read --scope Orders.Write
dotnet aspire run
```

Keep the token private. Open the Aspire dashboard and [place your first order](docs/getting-started/first-order.md). The [quickstart](docs/getting-started/quickstart.md) covers prerequisites and startup issues.

## What you get

- Versioned minimal APIs, Scalar, Microsoft Entra ID, idempotency and optimistic concurrency.
- EF Core and Azure SQL with a schema per module, an audit trail and a module generator.
- Service Bus with transactional outbox and inbox, background jobs and optional Durable Task workflows.
- Feature flags, validated runtime settings and OpenTelemetry traces across the API and Worker.
- Contract, architecture, integration and system tests, plus optional GitHub Actions deployment with managed identities.
- [NuGet package auditing](docs/reference/verification.md#nuget-package-auditing) that blocks builds on known vulnerabilities in direct and transitive dependencies.

## Documentation

[Browse the manual](docs/README.md) or start with [template switches](docs/reference/template-options.md), the [Inventory tutorial](docs/tutorials/inventory.md), [practical guides](docs/guides/README.md) or [architecture decisions](docs/adr/README.md).

For existing projects, read the [migration notes](CHANGELOG.md) and [upgrade guide](docs/guides/upgrade.md). To contribute, see [working on the template](docs/contributing.md) and [maintaining the documentation](website/README.md).

[MIT licence](LICENSE)
