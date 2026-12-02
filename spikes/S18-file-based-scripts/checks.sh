#!/usr/bin/env bash
# S18 local checks (Windows/Git Bash or Linux). Run from the spike folder. Restores files it changes.
set -u
cd "$(dirname "$0")"
export DOTNET_CLI_TELEMETRY_OPTOUT=1 DOTNET_NOLOGO=1
pkgs=Directory.Packages.props

echo "### T1: build + run with versionless #:package (versions from $pkgs)"
dotnet build scripts/hello.cs -v q 2>&1 | grep -E "error|warn|->" ; echo "build exit ${PIPESTATUS[0]}"
dotnet scripts/hello.cs -- --what-if; echo "run exit $?"

echo "### T2: change the central version (System.CommandLine 3.0.0 -> 2.0.0); does the script pick it up without a clean?"
cp $pkgs $pkgs.bak
sed -i 's#"System.CommandLine" Version="3.0.0"#"System.CommandLine" Version="2.0.0"#' $pkgs
dotnet scripts/hello.cs -- --what-if 2>&1 | head -3
echo "--- after dotnet build scripts/hello.cs"
dotnet build scripts/hello.cs -v q 2>&1 | grep -E " error |->"
dotnet scripts/hello.cs -- --what-if 2>&1 | head -2
mv $pkgs.bak $pkgs
dotnet build scripts/hello.cs -v q >/dev/null 2>&1

echo "### T3: without scripts/Directory.Build.props the solution settings leak in"
mv scripts/Directory.Build.props scripts/Directory.Build.props.off
dotnet build scripts/hello.cs -v q 2>&1 | grep -E "error|LEAK" | sed 's#^.*\(error [A-Z0-9]*\)#\1#' | sort -u | head -5
echo "build exit ${PIPESTATUS[0]}"
mv scripts/Directory.Build.props.off scripts/Directory.Build.props
dotnet build scripts/hello.cs -v q >/dev/null 2>&1; echo "restored; build exit $?"

echo "### T4: a #:package that has no central version"
printf '#:package Microsoft.Extensions.Logging\nSystem.Console.Out.WriteLine("x");\n' > scripts/nover.cs
dotnet build scripts/nover.cs -v q 2>&1 | grep -E "error" | sed 's#^.*\(error [A-Z0-9]*\)#\1#' | head -3
rm -f scripts/nover.cs

echo "### T5: lock file for a file-based app (RestorePackagesWithLockFile via #:property)"
printf '#:property RestorePackagesWithLockFile=true\n#:package System.CommandLine\nSystem.Console.Out.WriteLine(typeof(System.CommandLine.RootCommand).Assembly.GetName().Version);\n' > scripts/locked.cs
dotnet build scripts/locked.cs -v q 2>&1 | grep -E "error|->"
ls scripts | grep -i lock
dotnet build scripts/locked.cs -v q -p:RestoreLockedMode=true 2>&1 | grep -E "error|->"
rm -f scripts/locked.cs scripts/locked*.lock.json scripts/packages.locked*.json
