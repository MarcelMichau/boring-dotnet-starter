---
description: Generate Inventory, register it in the module catalogue and check its API contract.
---
# Add a module

Give Inventory its own database schema, permissions and tests. Start in the root of a [generated Acme.Shop solution](../getting-started/quickstart.md#create-a-solution) with Orders enabled.

## Generate Inventory

Install the module template from this solution. It already knows your project's namespace.

```sh
dotnet new install ./templates/module
dotnet new boring-module -n Inventory --allow-scripts yes
```

The script adds four projects to the solution. Look for the implementation and contracts under `src/Modules/Inventory/` and two test projects under `tests/Modules/Inventory/`.

## Register the module

Open `src/Modules/Acme.Shop.Modules/ModuleCatalog.cs`. Add Inventory to the existing list, keeping Orders in place.

```csharp title="ModuleCatalog.cs" {4}
public static IReadOnlyList<IModule> All { get; } =
[
    new Orders.OrdersModule(),
    new Acme.Shop.Inventory.InventoryModule(),
];
```

The catalogue is the single place where the hosts discover modules. If you skip this step, the architecture tests fail.

![The API and Worker both use the module catalogue to discover Orders and Inventory.](module-catalogue.svg)

## Check the contract

Run the architecture and contract tests. The new audit endpoint changes the OpenAPI document, so expect a snapshot difference.

```sh
dotnet test --project tests/Acme.Shop.ArchitectureTests
dotnet test --project tests/Acme.Shop.ContractTests
```

Review the diff for `GET /v1/inventory/audit` and unexpected changes. Once satisfied, update the snapshot from Bash and run the contract tests again.

```sh
UPDATE_SNAPSHOTS=1 dotnet test --project tests/Acme.Shop.ContractTests
dotnet test --project tests/Acme.Shop.ContractTests
```

Both suites should now pass. Review the generated files and snapshot together before committing. See [why registration is explicit](../adr/0026-add-modules-with-a-generated-item-template.md#decision).
