---
description: Restrict an Orders route to delegated users and check the difference between 401 and 403.
---
# Secure an endpoint

Use the [status endpoint](add-an-endpoint.md) to test the difference between a user and an application calling the same route. Run commands from `Acme.Shop/` with the local API running.

## 1. Pick a permission

Open `src/Modules/Orders/Acme.Shop.Orders.Contracts/OrdersPermissions.cs`. Reuse `Read` for a normal read. If an operation needs a distinct permission, add a constant and include it in `All`. The catalogue uses that list to build the Entra registrations.

## 2. Choose who can call it

The status endpoint already has `.RequirePermission(OrdersPermissions.Read)`. This admits users with the scope and services with the matching app role. To restrict it to delegated users, use this call instead in `GetOrderStatusEndpoint.cs`.

```csharp
.RequirePermission(OrdersPermissions.Read, delegatedOnly: true)
```

For sensitive reads such as audit history, review the [additional user role check](../reference/permissions.md). Keep checks on individual records in the handler.

## 3. Check both callers

Restart the API. Mint separate development tokens and use them one at a time in Scalar against the same existing order.

```sh
dotnet scripts/dev-token.cs -- --scope Orders.Read
dotnet scripts/dev-token.cs -- --role Orders.Read.All --name billing-service
```

The delegated-only route returns 200 for the first token and 403 for the second. Without a token expect 401. If both tokens fail with 401, confirm that the API loaded the local signing key [before startup](../getting-started/quickstart.md#start-aspire). Run the [architecture tests](verify-boundaries.md) and [review the OpenAPI change](run-tests.md#3-review-contract-changes). The operation should now say that only users can call it and omit `Orders.Read.All` from its security requirements.
