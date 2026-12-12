# Getting started

## Prerequisites

- The .NET 11 SDK
- An [Aspire container runtime](https://aspire.dev/get-started/prerequisites/) for SQL and Service Bus. Windows supports WSLc. Use `aspire doctor` and `$env:ASPIRE_CONTAINER_RUNTIME = 'wslc'` in PowerShell to select it explicitly. Inside WSL use Docker Engine or another supported Linux runtime.
- For Azure: an Azure subscription and the Azure CLI (`az login`)
- For GitHub setup: the GitHub CLI (`gh auth login`)

## Install the template

The `Boring.Templates` package isn't on NuGet yet. Install it from a clone of this repository:

```
dotnet new install ./template/content/boring
```

Or pack it and install the package, as `eng/verify-template.cs` does:

```
dotnet pack template/Boring.Templates.csproj -o artifacts
dotnet new install artifacts/Boring.Templates.0.1.0-dev.nupkg
```

## Create a solution

```
dotnet new boring -n Acme.Shop
```

The name becomes the solution name, the project prefix and the namespace root. It also names the Azure resources, in lower case with dots as dashes: `acme-shop`.

| Switch | Default | Effect |
|---|---|---|
| `--sample-module` | `true` | Includes the Orders sample module with its contracts, tests, consumer, workflow, job, audit and flag. `false` leaves `src/Modules` empty, ready for `boring-module`. |
| `--workflows` | `true` | Includes the Durable Task Scheduler: the Azure resource and local emulator, the Worker's registration and the sample workflow. |
| `--ci` | `github` | `github` adds GitHub Actions, the PSRule config and the GitHub steps in `scripts/bootstrap.cs`. `none` adds no CI/CD files. |
| `--skip-restore` | `false` | Skips the restore after creation. |

The architecture isn't switchable. Only genuinely optional parts have switches.

## Next steps

The generated solution has its own `README.md`, which covers:

- the local run (`dotnet aspire run`) and development tokens;
- tests;
- adding a module with `boring-module`, the module template the repository carries;
- where each kind of setting belongs;
- setting up an Azure environment with `scripts/bootstrap.cs`, deploying, and tearing it down with `scripts/teardown.cs`.

Read it next. Its source is [template/content/boring/README.md](../template/content/boring/README.md).
