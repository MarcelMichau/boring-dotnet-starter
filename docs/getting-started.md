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

## Upgrade an existing project

There's no upgrade script yet. Regenerate the old and new template output, diff them, and apply the patch:

1. **Start from a clean application branch** and read the [migration notes](../CHANGELOG.md). `.boring.json` records the original package version, name and switches. Each `src/Modules/<Name>/.boring-module.json` records its module separately, because a module can come from a different version.
2. **Generate `old` and `new` side by side, outside the app**, from the original and the target package. Install one version at a time and use identical inputs, changing only `-o old` to `-o new`, for example `dotnet new boring -n Acme.Shop --sample-module false --workflows false --ci none --skip-restore -o old`. For module changes, compare the two `boring-module` outputs generated with the recorded name and `withExample` switch. Keep build outputs and lock-file churn out of the patch.
3. **Preserve each existing `UserSecretsId`.** Generation randomizes them. In both scratch copies, set the API, AppHost and ServiceDefaults project IDs to the app's values; changing the API's ID disconnects the local token signing key. A newly introduced store keeps its fresh ID. Review other project-file changes normally.
4. **Make and apply the patch.** From the scratch parent, run `git diff --no-index --binary --output=upgrade.patch old new` (exit code 1 means there are differences). Review it, especially migrations, host wiring and custom modules. From the app root, run `git apply -p2 --check /path/to/upgrade.patch`, then `git apply -p2 /path/to/upgrade.patch`. If the check fails, merge by hand, or run `git apply -p2 --reject /path/to/upgrade.patch` on the clean branch, which applies the matching hunks; resolve and delete every `.rej` file. Never rewrite a shipped migration.
5. **Restore, build and test.** Run `dotnet restore -p:RestoreLockedMode=false`, review lock files and API contract changes, then build and test. Check the three `UserSecretsId`s again and call a protected endpoint with a local token. Keep the new provenance records only for upgrades you actually applied.

The provenance records name the commit the package was packed from. [Contributing](contributing.md#packing-a-reproducible-package) explains how to pack a package whose recorded commit is exact.
