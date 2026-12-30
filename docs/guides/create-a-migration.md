---
description: Add an EF Core index to Orders, inspect the SQL and test it against a real database.
---
# Create a database migration

Add an index for customer reference lookups in Orders. Start from a clean branch with the [local tools restored](../getting-started/quickstart.md#create-a-solution). Stop Aspire while scaffolding.

## 1. Change the model

In `src/Modules/Orders/Acme.Shop.Orders/Persistence/Configurations/OrderConfiguration.cs`, add this line after `builder.HasKey(order => order.Id);`.

```csharp
builder.HasIndex(order => order.CustomerReference);
```

## 2. Generate a new migration

From the solution root, select the module's project and context explicitly. `.config/dotnet-ef.json` makes the MigrationService the startup project, so EF finds the context of every module listed in `ModuleCatalog.All`. Neither command needs a running database.

```sh
dotnet ef migrations add IndexOrderCustomerReference -p src/Modules/Orders/Acme.Shop.Orders -c OrdersDbContext
dotnet ef migrations script --idempotent -p src/Modules/Orders/Acme.Shop.Orders -c OrdersDbContext -o orders.sql
```

Inspect the new migration, designer and updated snapshot under `Persistence/Migrations/`. In `orders.sql`, find `IX_Orders_CustomerReference` on `[orders].[Orders]`. The script includes earlier migrations too. Keep the review script out of the commit.

## 3. Exercise the migration

Run `dotnet test --project tests/Modules/Orders/Acme.Shop.Orders.IntegrationTests` with a container runtime. Start Aspire and check that `migrations` exits with code 0 before calling the API.

If you see unrelated operations in the new migration, compare your model with the snapshot on the target branch. Never edit a shipped migration. Use a new migration to correct a deployed schema. See [deployment order](../reference/deployment.md#database-migrations-in-azure).
