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

There's no upgrade script yet. Regenerate the old and new template output, diff them, and apply the patch:

1. **Start from a clean application branch** and read the [migration notes](../CHANGELOG.md). `.boring.json` records the original package version, name and switches. Each `src/Modules/<Name>/.boring-module.json` records its module separately, because a module can come from a different version.
2. **Generate `old` and `new` side by side, outside the app**, from the original and the target package. Install one version at a time and use identical inputs, changing only `-o old` to `-o new`, for example `dotnet new boring -n Acme.Shop --sample-module false --workflows false --ci none --skip-restore -o old`. For module changes, compare the two `boring-module` outputs generated with the recorded name and `withExample` switch. Keep build outputs and lock-file churn out of the patch.
3. **Preserve each existing `UserSecretsId`.** Generation randomizes them. In both scratch copies, set the API, AppHost and ServiceDefaults project IDs to the app's values; changing the API's ID disconnects the local token signing key. A newly introduced store keeps its fresh ID. Review other project-file changes normally.
4. **Make and apply the patch.** From the scratch parent, run `git diff --no-index --binary --output=upgrade.patch old new` (exit code 1 means there are differences). Review it, especially migrations, host wiring and custom modules. From the app root, run `git apply -p2 --check /path/to/upgrade.patch`, then `git apply -p2 /path/to/upgrade.patch`. If the check fails, merge by hand, or run `git apply -p2 --reject /path/to/upgrade.patch` on the clean branch, which applies the matching hunks; resolve and delete every `.rej` file. Never rewrite a shipped migration.
5. **Restore, build and test.** Run `dotnet restore -p:RestoreLockedMode=false`, review lock files and API contract changes, then build and test. Check the three `UserSecretsId`s again and call a protected endpoint with a local token. Keep the new provenance records only for upgrades you actually applied.

The provenance records name the commit the package was packed from. [Contributing](contributing.md#packing-a-reproducible-package) explains how to pack a package whose recorded commit is exact.
