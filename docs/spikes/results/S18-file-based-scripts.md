# S18 — File-based app scripts

- **Date**: 2026-12-02
- **Outcome**: pass. Two small additions to the design are proposed below: per-script lock files, and `.editorconfig` rules against a BOM.
- **Versions**: .NET SDK 11.0.100 (Windows 11 and Ubuntu on WSL2, kernel 6.18), System.CommandLine 3.0.0, Azure.Identity 1.21.0, Microsoft.CodeAnalysis.BannedApiAnalyzers 5.6.0.

## What was tested

[`spikes/S18-file-based-scripts/`](../../../spikes/S18-file-based-scripts/) is a mini repository root shaped like the template:
- `Directory.Packages.props`: central package management with transitive pinning.
- A root `Directory.Build.props` standing in for the solution's settings: warnings as errors, a `SOLUTION_PROPS` define, lock files, and BannedApiAnalyzers with `Console.WriteLine` banned. A script that inherited any of these would fail.
- An app project (`src/App`) that uses the same package as the script.
- `scripts/Directory.Build.props`, which deliberately doesn't import the parent.
- `scripts/hello.cs`: shebang `#!/usr/bin/env -S dotnet --`, versionless `#:package System.CommandLine` and `#:package Azure.Identity`, System.CommandLine parsing of `--what-if` / `--environment`.
- `.gitattributes`: `scripts/*.cs text eol=lf`.

Driver scripts: [`checks.sh`](../../../spikes/S18-file-based-scripts/checks.sh) (CPM, isolation, missing version, lock file), [`checks-lock.sh`](../../../spikes/S18-file-based-scripts/checks-lock.sh) (per-script lock files, locked mode), [`eol-check.sh`](../../../spikes/S18-file-based-scripts/eol-check.sh) (Windows clone with `core.autocrlf=true`, with and without the attribute), and [`shebang-linux.sh`](../../../spikes/S18-file-based-scripts/shebang-linux.sh) (Linux shebang execution and `dotnet build`, run in WSL with the SDK installed by the official `dotnet-install.sh`).

## Evidence

| Check | Result |
| --- | --- |
| `dotnet build scripts/hello.cs` + `dotnet scripts/hello.cs -- --what-if` (Windows) | Builds and runs. The script gets System.CommandLine **3.0.0**, the version in `Directory.Packages.props`, and so does `src/App` (`app System.CommandLine 3.0.0+297acf9…`). `obj/project.assets.json` of the virtual project shows `Azure.Identity/1.21.0` and `System.CommandLine/3.0.0`. |
| Change the central version to 2.0.0 and run again, without cleaning | Picks up `System.CommandLine 2.0.0+b0f34d5…` straight away. The cache does see the changed `Directory.Packages.props`. |
| Remove `scripts/Directory.Build.props` | `error RS0030: The symbol 'Console.WriteLine(string?)' is banned in this project`. The solution's settings leak into scripts without the isolating file; with it, no `LEAK` line and a clean build. |
| `#:package Microsoft.Extensions.Logging` with no central version | `error NU1010: The following PackageReference items do not define a corresponding PackageVersion item`. A clear failure, not a silent float. |
| Lock file with default settings | Written to `scripts/packages.lock.json`, one path shared by **every** script in the folder. |
| `NuGetLockFilePath=$(MSBuildProjectName).packages.lock.json` in `scripts/Directory.Build.props` | One lock file per script (`hello.cs.packages.lock.json`, `lock-a.cs.packages.lock.json`, …). `dotnet restore scripts/lock-a.cs --locked-mode` passes while unchanged. After a central version change it fails with `NU1004 … The packages lock file is inconsistent`. |
| Windows clone, `core.autocrlf=true`, **with** the attribute | `scripts/hello.cs`: LF. `src/App/Program.cs`: CRLF. |
| Same, **without** the attribute | `scripts/hello.cs`: `with CRLF line terminators`. |
| Linux: `git clone`, then `./scripts/hello.cs --what-if --environment prod` | Exec bit kept from git (`-rwxr-xr-x`). Prints both versions and `environment=prod what-if=True`, exit 0. `./scripts/hello.cs --help` reaches the script's own help, so the `--` separator works. |
| Linux: CRLF copy of the script | **Runs** (GNU `env -S` treats the trailing `\r` as whitespace). |
| Linux: copy with a UTF-8 BOM | `line 1: ﻿#!/usr/bin/env: No such file or directory`. Fails. |
| Linux: `dotnet build scripts/hello.cs` (what CI runs) | Succeeds. Output goes to `~/.local/share/dotnet/runfile/hello-<hash>/`, not into the repo. |

## Surprises / differences from the design docs

- **The default lock file location is shared by every script.** The design wants NuGet lock files, and `scripts/Directory.Build.props` (correctly) doesn't inherit the solution's `RestorePackagesWithLockFile`. If scripts turn lock files on with the defaults, they all write `scripts/packages.lock.json` and overwrite each other. `NuGetLockFilePath=$(MSBuildProjectName).packages.lock.json` gives each script its own file, and locked mode works per script.
- **A BOM is the real shebang hazard, not CRLF.** On Ubuntu with GNU coreutils, a CRLF script still ran. The docs require LF and no BOM; BSD `env` on macOS wasn't tested, so the LF rule stays. A BOM breaks execution outright, and Visual Studio can save new `.cs` files with one. `.gitattributes` can't strip it; `.editorconfig` `charset = utf-8` (not `utf-8-bom`) tells editors not to add it.
- **`Directory.Packages.props` changes don't need a cache clean.** The docs warn that "changes to implicit build files don't trigger rebuilds". That didn't happen for central package versions on SDK 11.0.100.
- **Isolation covers `Directory.Build.props` only.** If the solution ever adds a root `Directory.Build.targets`, scripts inherit it too, so `scripts/` would need its own `Directory.Build.targets`. The design has no targets file today.
- `Azure.Identity` 1.21.0 reports `AssemblyInformationalVersion` `1.53.0+c94768f…` (an Azure SDK build quirk). Use the package version, not the assembly attribute, when checking versions.
- File-based apps default to `PublishAot=true`; `scripts/Directory.Build.props` turns it off, since the scripts are only ever run, never published. That keeps Azure SDK trimming warnings out of the way if a script is ever published by mistake.
- WSL had no `dotnet` on `PATH`. The spike installed SDK 11.0.100 into `~/.dotnet-s18` for the test and removed it afterwards.

## Proposed design changes (needs user approval)

**Status (2026-12-02):** all three approved and applied to `design-template.md`, `design-solution-layout.md` and `decisions.md`.

1. **`design-template.md`, scripts:** `scripts/Directory.Build.props` also sets `RestorePackagesWithLockFile=true` and `NuGetLockFilePath=$(MSBuildProjectName).packages.lock.json`, so each script has its own committed `<name>.cs.packages.lock.json`. CI builds scripts in locked mode, like the solution.
2. **`design-template.md` / `design-solution-layout.md`, `.editorconfig`:** a `[scripts/*.cs]` section with `end_of_line = lf` and `charset = utf-8`, next to the existing `.gitattributes` rule. Note in the scripts section that a BOM breaks shebang execution.
3. **`design-template.md`, scripts:** add a one-line note that `scripts/` needs its own `Directory.Build.targets` if the solution ever gets one.

## Cleanup done

Nothing in Azure. Removed the throwaway clones (`%LOCALAPPDATA%\Temp\boring-s18`), the WSL clone and SDK install (`~/s18`, `~/.dotnet-s18`), and the spike's file-based app build caches on Windows and in WSL. `bin/` and `obj/` were removed from `src/App`.
