---
description: Prove that the architecture suite catches an EF Core dependency in the domain.
---
# Verify module boundaries

Use the generated architecture suite to catch accidental dependencies before review. This exercise needs only the SDK and a default solution.

## 1. Establish a baseline

```sh
dotnet test --project tests/Acme.Shop.ArchitectureTests
```

Resolve existing failures first. The suite inspects compiled assemblies and endpoint metadata, so rebuild after each edit.

## 2. Prove the rule catches a leak

In a scratch branch create `src/Modules/Orders/Acme.Shop.Orders/Domain/BoundaryProbe.cs`.

```csharp
namespace Acme.Shop.Orders.Domain;

internal sealed record BoundaryProbe(Microsoft.EntityFrameworkCore.DbContext Context);
```

Rerun the command. Expect [rule 5](../reference/architecture-tests.md) to flag the EF Core dependency. If the run stays green, check the namespace and whether the module is included in the build.

## 3. Restore the boundary

Delete only the probe file and rerun. Expect the suite to pass. In real code, load the aggregate in a handler and pass domain values into its methods. For cross-module changes, also review [which contracts can be referenced](../reference/dependencies.md).
