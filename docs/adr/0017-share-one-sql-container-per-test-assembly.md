# 0017. Share one SQL container per test assembly from a test AppHost

- **Status:** Accepted
- **Date:** 2026-12-02
- **Related:** [Testing](../architecture/testing.md), [ADR 0009](0009-test-real-composition-and-contracts.md)

## Context

Integration tests run against a real SQL engine, not the EF in-memory provider, as EF Core's guidance recommends. Starting a container per test class is slow, and Testcontainers would duplicate what Aspire already provides.

## Decision

- Each integration test assembly starts one SQL container from a SQL-only test AppHost, with `DistributedApplicationTestingBuilder.CreateAsync<TEntryPoint>()` in `[AssemblyInitialize]`, and disposes it in `[AssemblyCleanup]`.
- The fixture applies the module's migrations once. Test classes run in parallel and create their own data with unique IDs.
- `WebApplicationFactory<Program>` points the in-process API at that database.
- A failed start is retried once, then fails with every resource's state and log tail (`StartupDiagnostics` in `Starter.Testing`).

## Alternatives considered

- **The parameterless `DistributedApplicationTestingBuilder.Create()`** with only a SQL resource. It fails in a standalone test project with `No application host assembly was found`, because it looks for an assembly carrying `dcpclipath` metadata, which only an AppHost project has.

## Consequences

- The testing framework adds one small AppHost project. Its `Aspire.Hosting.AppHost` package generates the metadata the builder needs.
- Assembly-level hooks let every class share the database. Aspire's guide shows class-level hooks for a single class.
- Each module test assembly costs one SQL container, about 0.9 GiB at peak. `dotnet test --max-parallel-test-modules <n>` bounds memory without changing the fixture. The limit applies per test invocation, so overlapping runs still multiply the cost.
- Revisit sharing a container across assemblies only if, on a target runner, no parallelism setting fits both the memory budget and an acceptable duration. Before changing the design, compare a run-owned SQL AppHost with separate databases against the cases below, including simultaneous runs and failure cleanup.

## Evidence

Spike S08 (2026-12-02), on Aspire.Hosting.Testing 17.0.0 and MSTest.Sdk 4.5.2. The parameterless builder failed before it could add SQL. With the SQL-only AppHost, the fixture applied one migration, and two parallel test classes completed independent HTTP write and read round trips against one SQL Server container. The spike code was in `spikes/S08-sql-fixture` up to commit `2129602`.

A benchmark on 2026-12-12 measured the cost as modules grow. It ran on Windows with WSLc (16 logical processors, a 15.21 GiB WSLc memory limit), .NET SDK 11.0.101 and Aspire.Hosting.Testing 17.0.1. Each generated `boring-module --with-example` module contributed 13 integration tests. The timer covered prebuilt integration assemblies, including Aspire startup, migrations, tests and teardown:

| Modules | Parallel test modules | Wall time | Peak SQL memory | Peak containers | Passed |
| ---: | --- | ---: | ---: | ---: | ---: |
| 2 | Default | 35.4 s | 1,729 MiB | 2 | 26/26 |
| 10 | Default | 54.4 s | 9,295 MiB | 10 | 130/130 |
| 10 | 5 | 80.0 s | 4,274 MiB | 5 | 130/130 |
| 10 | 2 | 180.5 s | 1,719 MiB | 2 | 130/130 |

There were no startup retries. Two simultaneous runs used four distinct SQL endpoints and left no containers behind. A test host that exited abruptly after SQL became ready left no containers either. These are single observations on one machine. [Contributing](../contributing.md#sql-integration-test-benchmark) describes how to reproduce them with `eng/benchmark-sql.cs`.
