# Phase 7h — Template simplifications

12 December 2026

This implements the [first five recommendations](../research/template-simplification.md#changes-worth-making-first). The API, Worker, MigrationService, AppHost and module layout stay the same. See the [upgrade notes](../../CHANGELOG.md#phase-7h-template-simplifications) for existing projects.

## What changed

- Each integration test assembly keeps its own MSTest hooks. A shared `ModuleApiFixture` owns the metric listener, SQL container and API factory. It migrates Platform before the module. Failed startup disposes the resources without checking metrics, so metric violations cannot mask a migration failure. The MSTest cleanup hooks assert the metric rules and dispose the fixture even when the check fails.
- Options registrations use [AddOptionsWithValidateOnStart](https://learn.microsoft.com/en-us/dotnet/api/microsoft.extensions.dependencyinjection.optionsservicecollectionextensions.addoptionswithvalidateonstart?view=net-11.0). The runtime settings binder still runs at the concrete call site, and the API still validates the docs authority. Negative check 9 leaves the validator registered while removing startup validation.
- During composition the event registry pairs each handler with the publisher's source-generated JSON metadata. Dispatch does one lookup by consuming module and subject. The outbox still looks up metadata by CLR type, including for publications with no local subscribers.
- The script entry points use [file-based app includes](https://learn.microsoft.com/en-us/dotnet/core/sdk/file-based-apps#include) from `scripts/shared/`. The existing top-level script globs still pick up only executable files.
- AppHost returns the primary Entra resource directly. It still registers preauthorization when configured. Apps and jobs now share one SQL environment variable factory. Passing the connection expression directly to Aspire's `WithEnvironment` added six SQL owner grants in the default template during the review. The factory keeps the original provisioning parameter, and `VERIFY_INFRA=1` checks that only migrations receive `db_owner`.

## Checks

Before the review fixes, all eight generated variants built, and all five snapshot tests passed. Full container-backed suites passed for default (249), no-ci (249), modules (174) and orders-modules (264). The other four variants each passed 141 building block, architecture and contract tests.

The Dev, Prod and Prod-with-preauthorized-client publish trees matched the output from `b84fb86` byte for byte. A temporary extra SQL owner grant failed the new guard. In a disposable copy, an intentionally failing migration surfaced the original error and released the SQL container. Adding a forbidden metric tag failed assembly cleanup. Removing startup validation failed the architecture check in the API, Worker and order expiry job.

After review, the solution and a generated solution with Billing built without warnings. All 73 architecture tests passed. A forbidden tag triggered MSTest's `AssertFailedException` and the fixture released its listener. Dev publish output stayed byte-identical. The SQL guard passed for Dev and Prod with a preauthorized client, accepted a renamed module and rejected missing, extra and misassigned grants.

The [remaining opportunities](../research/template-simplification.md#further-opportunities-and-trade-offs) are deferred.
