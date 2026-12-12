# Ridgeline 10b — SQL containers per integration assembly

12 December 2026 · Local Windows run with WSLc

## What we measured

The [trial](ridgeline-lob-trial.md) raised a scaling question. Each module integration assembly
starts its own [SQL-only AppHost](../../template/content/boring/tests/Starter.TestAppHost/TestAppHost.cs).
How much does that cost as a solution grows, and how much can the test runner control?

| Modules | Parallel test modules | Wall time | Peak SQL memory | Peak containers | Startup retries | Passed |
| ---: | --- | ---: | ---: | ---: | ---: | ---: |
| 2 | Default | 35.4 s | 1,729 MiB | 2 | 0 | 26/26 |
| 2 | 2 | 35.1 s | 1,714 MiB | 2 | 0 | 26/26 |
| 10 | Default | 54.4 s | 9,295 MiB | 10 | 0 | 130/130 |
| 10 | 5 | 80.0 s | 4,274 MiB | 5 | 0 | 130/130 |
| 10 | 2 | 180.5 s | 1,719 MiB | 2 | 0 | 130/130 |

At ten modules the cap of five cut peak SQL memory by 54% and added 25.6 seconds.
The cap of two cut peak SQL memory by 82% and added 126.1 seconds.
The ten starts happened in five pairs. With only two modules the cap left concurrency unchanged.

### Isolation and interruption

- Two simultaneous invocations of the same two assemblies passed all 52 tests in 38.0 seconds
  with four simultaneous containers, four distinct SQL endpoints, no startup retries and a sampled
  peak of 3,427 MiB. No containers remained when checked after the runs.
- In a separate run the Billing test process exited with code 77 immediately after SQL became ready,
  before migrations, tests or assembly cleanup. The runner returned the expected failure after 20.2 seconds.
  WSLc listed no running or stopped containers 11.9 seconds later. This exercises abrupt test-host exit.
  It does not establish cleanup after a host machine failure or killing the entire process tree.

## Method and limits

- Windows build 26300.10251, 16 logical processors, 31.2 GiB usable host memory, WSLc 3.0.5.0
  with a 15.21 GiB memory limit, .NET SDK 11.0.101 and Aspire.Hosting.Testing 17.0.1.
  The [pinned Azure SQL image](../../template/content/boring/src/Hosts/Starter.AppHost/Infrastructure/SqlContainerImage.cs)
  was cached. A two-module pilot exercised the fixture before timing.
- The [benchmark](../../eng/benchmark-sql.cs) packs this checkout and generates an app without Orders or
  workflows. It adds two and then eight more `boring-module --with-example` modules. Every module contributes
  13 integration tests. Both solutions build in Debug with warnings as errors.
- The timer covers the [Microsoft.Testing.Platform CLI](https://learn.microsoft.com/dotnet/core/tools/dotnet-test-mtp)
  running prebuilt integration assemblies, including Aspire startup, migrations, tests and teardown.
  Packing, restore, compilation, system tests and the Service Bus sidecar are outside the timed run.
- The tool samples `wslc stats` concurrently for the running containers roughly every three seconds.
  Peak memory is the largest sum of current usage in one sample. Short spikes can be missed.
  Windows test processes, VM overhead and other host memory are excluded.
- The disposable fixture counts entries into the SQL startup attempt, including any second attempt
  made by [StartupDiagnostics](../../template/content/boring/tests/Starter.Testing/StartupDiagnostics.cs).
  It records only the SQL endpoint from the connection string. Each fixture creates the same
  `dbo.BenchmarkIsolation` table before applying migrations, so database reuse would fail the next create.
  The tool checks distinct endpoints, marker counts, test exits and container cleanup.
- These are single observations per setting on one machine. Hardware, background work, image pulls
  and the workload in a real module affect the result. Zero observed retries cannot establish a failure rate.

## Recommendation

Keep [one SQL container per test assembly](../design/design-testing.md) and leave the
CI runner settings unchanged. The runner can already bound memory use while keeping database ownership,
retries and cleanup local to the fixture. The limit applies to each test invocation independently,
so overlapping builds can still multiply the cost. The generated README's cap of two is useful on
memory-constrained machines. On this workstation, `dotnet test --max-parallel-test-modules 5`
is a useful starting point for ten modules when the full parallel run puts pressure on memory.

Revisit sharing if measurements on a target runner show that no parallelism setting fits both its
memory budget and acceptable test duration. Compare a run-owned SQL AppHost with separate databases
against these same cases, including simultaneous runs and failure cleanup, before changing the design.
This benchmark measures the current fixture only.

## Reproduce

Use Windows with the repository prerequisites and an idle WSLc session. The tool checks that the session
starts empty. Keep it dedicated to the benchmark while it runs. Choose a new scratch path outside the
checkout and allow room for ten SQL containers plus test processes before running the default case.

```powershell
$work = Join-Path ([System.IO.Path]::GetTempPath()) ("boring-sql-" + [guid]::NewGuid().ToString("N"))
dotnet eng/benchmark-sql.cs -- $work prepare
dotnet eng/benchmark-sql.cs -- $work default 2 overlap interrupt
dotnet eng/benchmark-sql.cs -- $work extend
dotnet eng/benchmark-sql.cs -- $work default 2 5
```

`prepare` uses an isolated `DOTNET_CLI_HOME` and instruments only the scratch app.
`extend` grows that same app from two to ten modules. Repeat timing modes as needed before or after
extending. The `overlap` case runs the two-module suite twice at once. The `interrupt` case targets Billing
only. The numeric modes pass `--max-parallel-test-modules` to each runner. Each result directory contains
`summary.txt`, `samples.csv` (elapsed seconds, running containers, total MiB) and per-run logs and markers.
The scratch directory is disposable after reviewing the measurements.
