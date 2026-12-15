---
description: Generate Acme.Shop and run the API and Worker locally with Aspire.
---
# Quickstart

Start with [Git, .NET 11 and a running container runtime](introduction.md#prepare-your-machine). No cloud sign-in is required.

## Install the template

The package is still in development. Install it from a public clone in your projects directory.

```sh
git clone https://github.com/MarcelMichau/boring-dotnet-starter.git
dotnet new install ./boring-dotnet-starter/template/content/boring
```

## Create a solution

Stay in the parent directory. Create the application alongside the clone with the [default switches](../reference/template-options.md#solution-options).

```sh
dotnet new boring -n Acme.Shop -o Acme.Shop
cd Acme.Shop
dotnet scripts/restore-tools.cs
```

The script restores the pinned tools. If the SDK reports that a command belongs to another tool on the first restore, the script retries once. Look for a successful restore before continuing.

If solution restore fails with `NU1901` through `NU1904`, follow [NuGet package auditing](../reference/verification.md#nuget-package-auditing) to trace and update the dependency.

## Start Aspire

Create a development token **before the first run**. This creates the signing key the API needs at startup. Copy the token printed on its own line and keep it private.

```sh
dotnet scripts/dev-token.cs -- --scope Orders.Read --scope Orders.Write
dotnet aspire run
```

Open the dashboard URL printed by Aspire. Under **Resources**, wait for `migrations` to finish with exit code 0 and for `api` and `worker` to become healthy. Jobs marked **Not started** run on demand.

Leave Aspire running and [place your first order](first-order.md). When you're finished, press **Ctrl+C** in the terminal running Aspire.

## If startup stalls

- **Containers won't start.** Run `dotnet aspire doctor` from the solution root. If you use WSLc on Windows, set `$env:ASPIRE_CONTAINER_RUNTIME = 'wslc'` in the same PowerShell session before starting Aspire.
- **The dashboard certificate isn't trusted.** Run `dotnet dev-certs https --trust` interactively and check for a desktop prompt. Verify with `dotnet dev-certs https --check --trust`. For Linux trust stores, follow [Aspire's certificate guidance](https://aspire.dev/app-host/certificate-configuration/).
- **The API reports a missing signing key.** Create the token, then restart the API from the dashboard.
