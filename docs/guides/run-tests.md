---
description: Choose a test project, review OpenAPI and event schema changes, and run the full suite.
---
# Run tests

Run these commands from the generated solution root. Start with the smallest project that exercises your change.

## 1. Check code without containers

```sh
dotnet scripts/restore-tools.cs
dotnet test --project tests/Modules/Orders/Acme.Shop.Orders.Tests
dotnet test --project tests/Acme.Shop.ArchitectureTests
dotnet test --project tests/Acme.Shop.ContractTests
```

Use the unit tests for business rules and the [architecture tests](verify-boundaries.md) for dependency and endpoint conventions. If you omitted Orders, substitute your own module's test project.

## 2. Exercise real dependencies

Start your container runtime. The tests manage their own resources. You can leave the development AppHost stopped.

```sh
dotnet test --project tests/Modules/Orders/Acme.Shop.Orders.IntegrationTests
dotnet test --project tests/Acme.Shop.SystemTests
```

Integration tests use SQL. System tests start the application through Aspire. If startup fails, inspect the first fixture error, check container image pulls and supply [stubs for external services](external-service.md).

## 3. Review contract changes

A local build rewrites `openapi/v1.json`. Event schemas change only when you accept them. After an intentional change, start from a clean snapshot directory. In Bash, regenerate the schemas, inspect the OpenAPI diff and check for new event files.

```sh
UPDATE_SNAPSHOTS=1 dotnet test --project tests/Acme.Shop.ContractTests
git diff -- openapi contracts
git status --short -- openapi contracts
dotnet test --project tests/Acme.Shop.ContractTests
```

Open any new schema files too. Commit only the expected changes with the implementation. A breaking change to a published event still fails with updates enabled. Publish a new version and keep the previous contract available.

## 4. Run the full suite

Run `dotnet test` and expect zero failures. If concurrent SQL containers exhaust memory, use `dotnet test --max-parallel-test-modules 2`. See [test projects](../reference/tests.md) for what each suite covers.
