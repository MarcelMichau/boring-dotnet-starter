---
description: Look up solution switches, module options and their effects on generated projects.
---
# Template options

Use `boring` to create a solution and `boring-module` to extend it. [Install the template](../getting-started/quickstart.md#install-the-template) before running these commands.

## Solution options

```sh
dotnet new boring -n Acme.Shop
```

| Option | Values | Default | Effect |
| --- | --- | --- | --- |
| `--name` | Text | Folder name | Also available as `-n`. Sets the project prefix and root namespace. |
| `--output` | Path | Current folder | Selects the destination directory. |
| `--sample-module` | Boolean | `true` | Includes Orders, contracts, tests, consumer, job, audit, flag and, with workflows enabled, a sample workflow. |
| `--workflows` | Boolean | `true` | Adds Durable Task Scheduler and its local emulator. |
| `--ci` | `github`, `none` | `github` | Adds GitHub Actions, PSRule, code scanning and GitHub bootstrap steps. |
| `--azure-short-name` | Text | Solution name | The app part of Azure resource names, such as `kv-<name>-prod-a1b2`. Up to 11 letters, digits or hyphens; longer values are cut. See [Azure infrastructure](../concepts/azure.md). |
| `--skip-restore` | Boolean | `false` | Skips the initial package restore. |

For a solution without Orders, workflows or GitHub Actions, run the following command. SQL and Service Bus remain part of the application.

```sh
dotnet new boring -n Acme.Shop --sample-module false --workflows false --ci none
```

## Module options

Run [the module template](../guides/add-a-module.md#generate-inventory) from the generated repository root.

| Option | Example | Effect |
| --- | --- | --- |
| `--name` | `Inventory` | Names the module and its projects. |
| `--with-example` | `true` | Adds a sample feature, migration and tests. Omitted by default. |
| `--allow-scripts` | `yes` | Lets the template add projects to the solution. Use `no` for manual instructions. |

## Inspect installed templates

```sh
dotnet new boring --help
dotnet new boring-module --help
```

The second command requires the module template from the generated solution.
