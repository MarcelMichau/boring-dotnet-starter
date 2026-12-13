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

1. Start with a clean application branch. Read the [migration notes](../CHANGELOG.md). Use `.boring.json`
   for the original package version, name and switches. Check each `src/Modules/<Name>/.boring-module.json`
   separately, since a module can come from a different version.
2. Outside the app, generate sibling directories `old` and `new` from the original and target packages.
   Install one version at a time. Use identical inputs for both, changing only `-o old` to `-o new`.
   For example, `dotnet new boring -n Acme.Shop --sample-module false --workflows false --ci none --skip-restore -o old`.
   For module changes, compare the two corresponding `boring-module` outputs using the recorded name and
   `withExample` switch. Keep generated build outputs and lock-file churn out of the patch.
3. **Preserve each existing `UserSecretsId`.** Generation randomizes these IDs. In both scratch copies,
   set the API, AppHost and ServiceDefaults project IDs to their respective values from the app.
   Changing the API ID disconnects the local token signing key. For a newly introduced store keep its
   fresh unique ID. Review all other project-file changes normally.
4. From the scratch parent, run `git diff --no-index --binary --output=upgrade.patch old new`.
   Exit code 1 means there are differences. Review the patch, especially migrations, host wiring and
   custom modules. From the app root, run `git apply -p2 --check /path/to/upgrade.patch`, then
   `git apply -p2 /path/to/upgrade.patch`. If the check fails, merge by hand or use
   `git apply -p2 --reject /path/to/upgrade.patch` on the clean branch. That applies matching hunks
   immediately. Resolve every `.rej` file and remove it after review. Never rewrite a shipped migration.
5. Restore with `dotnet restore -p:RestoreLockedMode=false`, review lock files and API contract changes,
   then build and test. Check the three IDs again and run a protected request with a local token.
   Keep the new provenance records only for upgrades actually applied.

For a reproducible package, pack a clean checkout. The SDK records its [source revision](https://learn.microsoft.com/dotnet/core/project-sdk/msbuild-props#sourcerevisionid)
in both records. Uncommitted edits can have the same recorded commit as their base. Folder installs
and exports without Git metadata can have an empty commit. For an exact export of a known commit,
supply `-p:SourceRevisionId=<full commit SHA>` when packing. Packing requires 40 hexadecimal characters
for a nonempty revision. When the SDK detects a Git checkout, the value must match its current commit.
For an export without Git metadata, verify the commit before exporting because packing can check only
the format. For a trial with unpublished edits, retain the package and record the tree hash separately.
A tree hash cannot identify the commit to check out.
