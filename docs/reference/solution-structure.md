# Solution structure

Replace `Starter` with your solution name. For example, `Starter.Api` becomes `Acme.Shop.Api`. See [module anatomy](../concepts/modules.md#module-anatomy-orders) for the files inside Orders.

## Solution layout

```text
Starter.slnx
global.json                  # pins .NET 11 SDK; dotnet test in Microsoft.Testing.Platform mode
Directory.Build.props        # net11.0, C# 15, nullable, warnings-as-errors, analyzers (incl. BannedApiAnalyzers)
Directory.Packages.props     # Central Package Management (shared with scripts/)
NuGet.config                 # nuget.org only, package source mapping for every package
BannedSymbols.txt            # DateTime.Now/UtcNow, Task.Result/Wait/WaitAll, UseInMemoryDatabase, …
BannedSymbols.EnvironmentChecks.txt # IsDevelopment()/IsEnvironment() etc., banned outside Hosts
ps-rule.yaml                 # PSRule for Azure options
.ps-rule/                    # analyse.ps1 + justified, environment-scoped suppressions
.editorconfig                # incl. [scripts/**.cs]: LF, UTF-8 without BOM (shebang)
.gitattributes               # scripts/**/*.cs eol=lf
.github/workflows/           # ci.yml, deploy.yml + deploy-environment.yml (aspire deploy: dev, prod), codeql.yml
openapi/                     # committed, build-generated OpenAPI documents (v1.json)
contracts/                   # committed integration-event JSON Schemas
scripts/                     # .NET file-based apps: bootstrap.cs, teardown.cs, dev-token.cs, restore-tools.cs, test.cs
  shared/                    # C# helpers included by the script entry points with #:include
templates/module/            # the boring-module item template, names already substituted
docs/                        # runbooks.md, data-handling.md, external-services.md
src/
  Hosts/
    Starter.AppHost/         # Aspire: resources, wiring, Service Bus topology, Entra Bicep, Azure publish settings,
                             # shared settings (appsettings.json: SharedSettings), forwarded to every app and job
    Starter.ServiceDefaults/ # OpenTelemetry, health checks, resilience, service discovery, App Configuration,
                             # Key Vault references, shared-settings flattening
    Starter.Api/             # composition root only: auth, versioning, OpenAPI, Scalar, module registration
    Starter.Worker/          # composition root only: consumers, outbox relay, workflows, job runner
                             # (scheduled jobs, dlq-replay, smoke-test, audit-retention, audit-erase)
    Starter.MigrationService/# applies every module's EF migrations, then exits
  BuildingBlocks/
    Starter.SharedKernel/    # AggregateRoot, IDomainEvent, shared error cases, audit and personal-data attributes,
                             # ICurrentActor/IActorContext interfaces, IIntegrationEvent
    Starter.Messaging/       # outbox/inbox entities + EF config, relay, processors, dispatcher
    Starter.Modularity/      # what module code uses: IModule, permissions, error -> ProblemDetails mapping, idempotency +
                             # If-Match filters (IIdempotencyStore), ICurrentActor implementation, audit interceptor and
                             # audit-trail reading, module DbContext + migration helpers, runtime options, RequireFeature,
                             # IJob/JobDescription
    Starter.Platform/        # host composition, hosts only: AddApiPlatform (auth, versioning,
                             # OpenAPI + Scalar, rate limits, timeouts), feature-management + App Configuration refresh,
                             # caching, the idempotency store + platform schema, PlatformJobs, audit maintenance, role
                             # membership the MigrationService applies
  Modules/
    Starter.Modules/         # the module catalog: ModuleCatalog.All, the one explicit list; the only project referencing modules
    Orders/
      Starter.Orders/            # the module: internal by default
      Starter.Orders.Contracts/  # public surface: integration events, permissions, IOrdersModule query API
tests/
  Starter.Testing/                       # shared helpers: SQL fixture, token minting, API factory, auth-matrix
  Starter.TestAppHost/                   # SQL-only AppHost for the integration fixtures
  Starter.ArchitectureTests/             # ArchUnitNET + endpoint-metadata rules
  Starter.BuildingBlocks.Tests/          # unit: building blocks + service defaults
  Starter.ContractTests/                 # OpenAPI drift, event-schema compatibility
  Modules/Orders/
    Starter.Orders.Tests/                # unit: domain
    Starter.Orders.IntegrationTests/     # API in-process + real SQL engine
  Starter.SystemTests/                   # whole AppHost via Aspire.Hosting.Testing
```

See [Testing](tests.md) for what each test project covers.
