---
description: Generate Acme.Shop and run its API and Worker locally with Aspire.
---
# Quickstart

Run the sample Orders application on your machine. You need Git, the .NET 11 SDK and an [Aspire container runtime](https://aspire.dev/get-started/prerequisites/). You can leave Azure and GitHub sign-in for deployment.

## Install the template

The package is still in development. From a directory where you keep projects, install it from a public clone.

```sh
git clone https://github.com/MarcelMichau/boring-dotnet-starter.git
dotnet new install ./boring-dotnet-starter/template/content/boring
```

## Create a solution

Use the [default switches](../reference/template-options.md#solution-options) to include Orders and durable workflows. Create the application alongside the clone.

```sh
dotnet new boring -n Acme.Shop -o Acme.Shop
cd Acme.Shop
dotnet tool restore
```

## Start Aspire

Create a development token **before the first run**. This creates the signing key the API needs at startup. Keep the token private.

```sh
dotnet scripts/dev-token.cs -- --scope Orders.Read --scope Orders.Write
dotnet aspire run
```

Open the dashboard URL printed by Aspire. Wait for migrations to finish and check that the API and Worker are running. Open the API endpoint and visit `/scalar/` to explore the Orders operations.

If the API reports a missing signing key after you create your token, restart the API. For certificate or container issues, see the README in your generated solution.

## Explore the code

Follow a request from `src/Modules/Orders/Acme.Shop.Orders/Features/PlaceOrder/` to the [message outbox](../concepts/reliable-messaging.md#publishing-an-event), or [add an Inventory module](../guides/add-a-module.md).
