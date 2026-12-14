---
description: Compare two template versions, preserve local secrets IDs and apply a reviewed patch.
---
# Upgrade a generated solution

Apply only the template changes your app needs. There is no automatic upgrade script. Start on a clean application branch and read the [migration notes](../../CHANGELOG.md).

## 1. Reproduce the original inputs

Read `.boring.json` for the package version, commit, name and switches. Each `src/Modules/<Name>/.boring-module.json` records its own version, module name and `withExample` choice. A module may predate the rest of the solution.

Create an empty scratch directory outside your app. Install the original template package, then generate `old` there. Install the target package and generate `new` with the same inputs. For example, for an app without Orders, workflows or CI, run the first command with the old template and the second after switching versions.

```sh
dotnet new boring -n Acme.Shop --sample-module false --workflows false --ci none --skip-restore -o old
dotnet new boring -n Acme.Shop --sample-module false --workflows false --ci none --skip-restore -o new
```

For each added module, compare [module generation](add-a-module.md) in separate scratch solutions using the module's recorded version and the target version. Use the recorded name and include `--with-example` only when originally selected. Review module-specific changes separately from solution changes.

## 2. Remove generation noise

In both copies set each existing `UserSecretsId` in the API, AppHost and ServiceDefaults projects to the value from your application. Generation randomises these IDs. Changing the API ID disconnects the local token signing key. Keep fresh IDs for newly introduced stores. Exclude build output and incidental lock-file churn.

## 3. Review and apply the patch

From the scratch parent, create the patch. Exit code 1 means differences were found.

```bash
git diff --no-index --binary --output=upgrade.patch old new
patch="$PWD/upgrade.patch"
git apply --stat "$patch"
```

Inspect the patch itself, especially migrations, host wiring and custom modules. Never rewrite a shipped migration. In the same shell change to your application root and check the patch before applying it.

```bash
git apply -p2 --check "$patch" && git apply -p2 "$patch"
```

If the check fails, merge by hand. Alternatively, on the clean branch use `git apply -p2 --reject "$patch"` to apply matching hunks. Resolve and delete every `.rej` file before continuing.

## 4. Verify the result

```sh
dotnet restore -p:RestoreLockedMode=false
dotnet build
dotnet test
```

Review lock files and [contract changes](run-tests.md#3-review-contract-changes). Recheck the secrets IDs and [call a protected endpoint](../getting-started/first-order.md) with a local token. Keep new provenance records only for upgrades actually applied. See [reproducible packages](../contributing.md#packing-a-reproducible-package) if you need to rebuild an exact revision.
