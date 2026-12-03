# Starter

A modular-monolith API and Worker on .NET 11, run locally with Aspire and deployed to Azure Container Apps.

## Prerequisites

- .NET 11 SDK (the version in `global.json`)
- Docker, or another OCI runtime, for SQL Server and the Service Bus emulator
- For Azure: the Azure CLI (`az login`)
<!--#if (ci == "github") -->
- For GitHub setup: the GitHub CLI (`gh auth login`)
<!--#endif -->

The repository pins its .NET tools, the Aspire CLI and `dotnet-ef`, in `.config/dotnet-tools.json`. Restore them once
per clone:

```
dotnet tool restore
```

`dotnet aspire` and `dotnet ef` then run the pinned versions. A workstation-wide Aspire CLI works too, as `aspire`.

## Run locally

```
dotnet aspire run
```

The AppHost starts SQL Server, Redis and the Service Bus emulator, applies the migrations (`migrations`), then starts
the API and the Worker. The Aspire dashboard shows logs, traces and metrics. Scalar is at `/scalar/` on the API.

Every API endpoint needs a token. Locally the API trusts development tokens from `scripts/dev-token.cs`: scopes for a
user caller, app roles (a permission plus `.All`) for a service caller, as Entra issues them:

```
dotnet scripts/dev-token.cs -- --scope Orders.Read --scope Orders.Write
dotnet scripts/dev-token.cs -- --role Orders.Read.All --name billing-service
```

The token is printed on its own line; send it as `Authorization: Bearer <token>`.

## Tests

```
dotnet test
```

Unit and architecture tests need nothing else. Integration and system tests start containers through Aspire, so they
need Docker.

## Settings

Where a setting lives is decided by who owns it (`docs/runbooks.md` lists the ones people change in Azure):

- **Host settings** (one host reads them): that host's `appsettings.json` and `appsettings.{Environment}.json`.
- **Shared settings** (more than one host reads them): `config/shared.json` and `config/shared.{Environment}.json`. In
  Azure each deploy writes them to App Configuration as an immutable snapshot.
- **Feature flags and runtime settings** (people change them without a deploy): App Configuration in Azure, the
  `feature_management` and `Runtime` sections of `appsettings.Development.json` locally.
- **Secrets**: Key Vault. Never in files, environment variables or App Configuration values.

The apps run as `Development` locally, `Testing` in tests, and `Dev` and `Prod` in Azure.

## Azure

Each environment (`dev`, `prod`) lives in its own resource group, `rg-<app>-<env>`, where `<app>` is the solution name in lower case with dots as dashes. Set one up once with
`scripts/bootstrap.cs`, signed in as someone who can create resource groups and assign roles in the subscription. An
Entra admin must also grant the deploy identity Microsoft Graph `Application.ReadWrite.OwnedBy`; the script does it when
you can, and otherwise prints the command for an admin.

```
dotnet scripts/bootstrap.cs -- --environment dev --subscription <id> --location <region> --what-if
<!--#if (ci == "github") -->
dotnet scripts/bootstrap.cs -- --environment dev --subscription <id> --location <region> --dev-allowed-ips <your-ip>/32
dotnet scripts/bootstrap.cs -- --environment prod --subscription <id> --location <region> --prod-reviewers <user-or-org/team>
<!--#else -->
dotnet scripts/bootstrap.cs -- --environment dev --subscription <id> --location <region> --oidc-subject <subject>
<!--#endif -->
```

The script creates the resource group, a deploy identity with a federated credential for your CI system's OIDC token,
and its role assignments. Role Based Access Control Administrator is limited to the roles the AppHost grants, which the
script reads from `aspire publish`. Rerun it when the AppHost starts granting a new role. It is safe to rerun at any
time.
<!--#if (ci == "github") -->

It also creates the GitHub Environment and its variables: the deploy identity's client ID, the tenant, subscription,
location and resource group. There are no secrets. Pushing to `main` deploys dev; prod waits for a reviewer.
<!--#endif -->

Deploys run `aspire deploy --environment <env> --non-interactive` as the deploy identity. They build the images, apply
the infrastructure, run the migration job (which also writes the shared-settings snapshot), then roll out the API and
the Worker.

To remove an environment, including the Entra app registrations that deleting the resource group leaves behind:

```
dotnet scripts/teardown.cs -- --environment dev --subscription <id> --what-if
dotnet scripts/teardown.cs -- --environment dev --subscription <id>
```

Every script takes `--what-if`, which prints the plan and changes nothing, and `--help`.
