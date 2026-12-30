---
description: Generate an Inventory module in Acme.Shop and seed two stock items in its own SQL schema.
---
# Build an Inventory module

Place an order for two units of `SKU-1` and watch its balance fall from 100 to 98. Then replay a message and prove that the Worker applies the change only once.

You’ll [create a stock endpoint](stock-endpoint.md), [connect Orders to Inventory](stock-event.md), [test redelivery](stock-replay.md) and [follow a live trace](stock-trace.md). Everything runs locally with the default template. No Azure subscription or GitHub account is needed.

## 1. Generate the solution

Check the [prerequisites](../getting-started/introduction.md#prepare-your-machine) and [install the template](../getting-started/quickstart.md#install-the-template). Use a fresh directory. Keep Orders and workflows enabled and leave Aspire stopped while you make the changes.

```sh
dotnet new boring -n Acme.Shop -o Acme.Shop
cd Acme.Shop
dotnet scripts/restore-tools.cs
dotnet new install ./templates/module
dotnet new boring-module -n Inventory --allow-scripts yes
```

Run all remaining commands from `Acme.Shop/`. Look for the implementation and contracts under `src/Modules/Inventory/` and two test projects under `tests/Modules/Inventory/`.

## 2. Register Inventory

The generation script adds the project references. In `src/Modules/Acme.Shop.Modules/ModuleCatalog.cs`, replace the `All` property so the hosts discover both modules.

```csharp
public static IReadOnlyList<IModule> All { get; } =
[
    new Orders.OrdersModule(),
    new Acme.Shop.Inventory.InventoryModule(),
];
```

## 3. Model one balance per SKU

Work in `src/Modules/Inventory/Acme.Shop.Inventory/`. Create `Domain/StockItem.cs`.

```csharp
namespace Acme.Shop.Inventory.Domain;

internal sealed class StockItem(string sku, int available)
{
    public string Sku { get; private set; } = sku;
    public int Available { get; private set; } = available;

    public void Allocate(int quantity)
    {
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(quantity);
        Available = checked(Available - quantity);
    }
}
```

This exercise tracks two products. Orders for other SKUs leave these balances alone. A negative balance represents demand beyond available stock. We’ll leave rejection, replenishment and cancellation handling outside this exercise.

## 4. Map the table

In `Persistence/InventoryDbContext.cs`, add `using Acme.Shop.Inventory.Domain;` and put this property beside `AuditEntries`.

```csharp
public DbSet<StockItem> StockItems => Set<StockItem>();
```

Insert the mapping immediately after `modelBuilder.HasDefaultSchema(Schema);` inside `OnModelCreating`.

```csharp
modelBuilder.Entity<StockItem>(item =>
{
    item.HasKey(stock => stock.Sku);
    item.Property(stock => stock.Sku).HasMaxLength(50);
    item.Property<byte[]>("Version").IsRowVersion();
    item.HasData(new StockItem("SKU-1", 100), new StockItem("SKU-2", 100));
});
```

The SKU length matches the Orders input limit. SQL Server changes `Version` on each update, so EF Core can detect two consumers trying to overwrite the same balance. The inbox solves a different problem, which you’ll test later.

## 5. Generate the migration

```sh
dotnet ef migrations add AddStockItems -p src/Modules/Inventory/Acme.Shop.Inventory -c InventoryDbContext -o Persistence/Migrations
```

Open the new `AddStockItems` migration under `Persistence/Migrations/`. Its `Up` method should create `inventory.StockItems` and insert two rows with 100 units each. If EF cannot find the context, check the project path, check that `ModuleCatalog.All` lists the module, and run `dotnet build` to see compilation errors.

Next, [read the opening balances through the API](stock-endpoint.md).
