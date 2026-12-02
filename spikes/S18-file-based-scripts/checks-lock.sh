#!/usr/bin/env bash
# S18 T5b: lock files for file-based apps. Default path is scripts/packages.lock.json (shared by every script);
# try a per-script NuGetLockFilePath, and locked-mode restore.
set -u
cd "$(dirname "$0")"
rm -f scripts/packages.lock.json
for s in a b; do
  pkg=$([ $s = a ] && echo System.CommandLine || echo Azure.Identity)
  printf '#:property RestorePackagesWithLockFile=true\n#:property NuGetLockFilePath=$(MSBuildProjectName).packages.lock.json\n#:package %s\nSystem.Console.Out.WriteLine("%s");\n' "$pkg" "$s" > scripts/lock-$s.cs
  dotnet build scripts/lock-$s.cs 2>&1 | grep -E " error |Build succeeded" | head -2
done
ls scripts | grep -i lock
echo "--- locked mode, unchanged"
dotnet restore scripts/lock-a.cs --locked-mode 2>&1 | grep -E "error|Restored|up-to-date" | head -2; echo "exit ${PIPESTATUS[0]}"
echo "--- locked mode after central version change"
cp Directory.Packages.props Directory.Packages.props.bak
sed -i 's#"System.CommandLine" Version="3.0.0"#"System.CommandLine" Version="2.0.15"#' Directory.Packages.props
dotnet restore scripts/lock-a.cs --locked-mode 2>&1 | grep -E "error" | sed 's#^.*\(error [A-Z0-9]*\)#\1#' | head -2; echo "exit ${PIPESTATUS[0]}"
mv Directory.Packages.props.bak Directory.Packages.props
rm -f scripts/lock-*.cs scripts/*.lock.json
