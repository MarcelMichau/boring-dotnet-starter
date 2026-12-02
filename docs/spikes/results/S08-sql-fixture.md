# S08 — SQL-only Aspire test fixture

- **Date**: 2026-12-02
- **Outcome**: fail for the parameterless fixture as designed
- **Versions**: .NET SDK 11.0.100, Aspire.Hosting.Testing and Aspire.Hosting.SqlServer 17.0.0, MSTest.Sdk 4.5.2, EF Core and Microsoft.AspNetCore.Mvc.Testing 11.0.0

## What was tested

An MSTest assembly calls `DistributedApplicationTestingBuilder.Create()` from `[AssemblyInitialize]` without referencing an AppHost. The fixture is set up to start SQL Server, apply a generated EF Core migration, and share an in-process API factory across two test classes. The tests use unique IDs and a rendezvous to verify class-level parallel execution.

## Evidence

- The API and tests compiled with warnings as errors. The EF 11 CLI generated the Orders migration and snapshot.
- From `spikes/S08-sql-fixture`, run `dotnet test --project Tests/Tests.csproj -- --report-trx`. Microsoft.Testing.Platform ran the assembly and reported two failed tests during initialization.
- Both failures reported `InvalidOperationException: No application host assembly was found` at `TestingBuilder.CreateInnerBuilder`, before the code could add its SQL resource. No migration or HTTP round trip ran.
- The [Aspire 17.0.0 source](https://github.com/microsoft/aspire/blob/v17.0.0/src/Aspire.Hosting.Testing/DistributedApplicationTestingBuilder.cs) shows that the parameterless call searches the current stack for an assembly carrying `dcpclipath` metadata. A test assembly with the two hosting packages and the API project reference does not carry that metadata. The exception suggests the legacy AppHost SDK, which the [Aspire 17 project docs](https://aspire.dev/get-started/aspire-sdk/) mark obsolete.

## Surprises / differences from the design docs

The parameterless API still exists in 17.0.0. Its AppHost assembly discovery fails in a standalone test project before it can build or start the SQL-only fixture.

## Proposed design changes (needs user approval)

Test the planned fallback, a minimal test-only AppHost that declares SQL Server and its database. Start it with the project-typed Aspire testing API, using the documented Aspire 17 setup. Keep one shared fixture per MSTest assembly and rerun the migration and the two parallel HTTP tests before changing the design.

## Cleanup done

No containers started. `wslc container ps -a` confirmed there were no spike containers. No Azure resources were created.
