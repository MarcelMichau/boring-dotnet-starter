# Getting started

Start with the [introduction and prerequisites](getting-started/introduction.md) or go straight to the [quickstart](getting-started/quickstart.md). You can complete the walkthrough without Azure or GitHub sign-in.

## Install the template

[Install from a clone](getting-started/quickstart.md#install-the-template) while the template is unpublished. To test the packaged version instead, run these commands from the repository root.

```sh
dotnet pack template/Boring.Templates.csproj -o artifacts
dotnet new install artifacts/Boring.Templates.0.1.0-dev.nupkg
```

## Create a solution

Choose [template options](reference/template-options.md), then [generate and run Acme.Shop](getting-started/quickstart.md#create-a-solution). The solution name sets the project prefix and root namespace. Azure resource names use lower case and replace dots with dashes, so `Acme.Shop` becomes `acme-shop`.

## Next steps

[Place your first order](getting-started/first-order.md) and [explore the solution](getting-started/explore.md). The generated README covers tests, environment setup, deployment and teardown for your selected switches.

## Upgrade an existing project

Follow [Upgrade a generated solution](guides/upgrade.md) to compare template versions and apply changes to your solution and modules.
