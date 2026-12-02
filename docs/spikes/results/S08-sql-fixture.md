# S08 — SQL-only Aspire test fixture

- **Date**: 2026-12-02
- **Outcome**: pass with a SQL-only AppHost. The parameterless fixture failed.
- **Versions**: .NET SDK 11.0.100, Aspire.Hosting.Testing and Aspire.Hosting.SqlServer 17.0.0, MSTest.Sdk 4.5.2, EF Core and Microsoft.AspNetCore.Mvc.Testing 11.0.0

## What was tested

The initial MSTest assembly called `DistributedApplicationTestingBuilder.Create()` from `[AssemblyInitialize]` without referencing an AppHost. The fallback starts a SQL-only AppHost with `CreateAsync<SqlTest.AppHost>()`. One assembly fixture waits for the database, applies a generated EF Core migration, and shares an in-process API factory across two test classes. The tests use unique IDs and a rendezvous to verify class-level parallel execution.

## Evidence

- The API and tests compiled with warnings as errors. The EF 11 CLI generated the Orders migration and snapshot.
- From `spikes/S08-sql-fixture`, run `dotnet test --project Tests/Tests.csproj -- --report-trx`. Microsoft.Testing.Platform ran the assembly and reported two failed tests during initialization.
- Both failures reported `InvalidOperationException: No application host assembly was found` at `TestingBuilder.CreateInnerBuilder`, before the code could add its SQL resource. No migration or HTTP round trip ran.
- The [Aspire 17.0.0 source](https://github.com/microsoft/aspire/blob/v17.0.0/src/Aspire.Hosting.Testing/DistributedApplicationTestingBuilder.cs) shows that the parameterless call searches the current stack for an assembly carrying `dcpclipath` metadata. A test assembly with the two hosting packages and the API project reference does not carry that metadata. The exception suggests the legacy AppHost SDK, which the [Aspire 17 project docs](https://aspire.dev/get-started/aspire-sdk/) mark obsolete.
- The same test command passed both tests with the SQL-only AppHost on WSLc. The assembly fixture asserted one applied migration, and both test classes reached the rendezvous and completed independent HTTP write and read round trips against the shared database. WSLc showed one SQL Server container during the run.

## Surprises / differences from the design docs

The parameterless API still exists in 17.0.0. Its AppHost assembly discovery fails in a standalone test project before it can start SQL Server. The `Aspire.Hosting.AppHost` package generated the required metadata in the test AppHost from the installed CLI bundle. The [testing guide](https://aspire.dev/testing/manage-app-host/?testing-framework=mstest#use-the-distributedapplicationtestingbuilder-class) uses class-level hooks in its single-class example. This fixture uses assembly hooks so both classes share the database.

## Proposed design changes (needs user approval)

Approved and recorded in the testing design and decisions summary. Use a SQL-only test AppHost with one shared fixture per test assembly and class-level parallelism.

## Cleanup done

`wslc container ps -a` confirmed that the SQL container was removed after assembly cleanup. No Azure resources were created.
