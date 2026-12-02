# Modules

One folder per module, each with two projects (design-solution-layout.md):

```
src/Modules/<Module>/
  Starter.<Module>/             # the module: internal by default; only <Module>Module is public
  Starter.<Module>.Contracts/   # public surface: integration events, permissions, query API
```

Add a module with `dotnet new boring-module -n <Module>` from the repository root, then add the registration lines it prints.
The architecture tests fail until every module a host references is registered in that host.
