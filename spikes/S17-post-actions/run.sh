#!/usr/bin/env bash
# S17 spike driver: pack, install, instantiate the outer template, then the generated module template.
set -u
HERE="$(cd "$(dirname "$0")" && pwd)"
WORK="${1:?usage: run.sh <workdir outside any project>}"
export DOTNET_CLI_TELEMETRY_OPTOUT=1 DOTNET_NOLOGO=1
rm -rf "$WORK" "$HERE/bin" "$HERE/obj"
mkdir -p "$WORK"

echo "=== pack"
VER=0.0.$(date +%s); dotnet pack "$HERE/Spike.Templates.csproj" -o "$WORK/pkg" -v q -p:PackageVersion=$VER || exit 1
unzip -l "$WORK/pkg/"*.nupkg | grep -i template.config

echo "=== install"
dotnet new uninstall Spike.S17.Templates >/dev/null 2>&1
dotnet new install "$WORK/pkg/Spike.S17.Templates.$VER.nupkg" || exit 1
echo "=== templates registered from the package"
dotnet new list s17

echo "=== instantiate outer"
cd "$WORK" && dotnet new s17-boring -n Acme.Shop || exit 1
cd "$WORK/Acme.Shop"
echo "--- inner template.json after outer substitution"
cat templates/module/.template.config/template.json | grep -n "Acme\|Starter\|ModuleName" | head -20
echo "--- inner module source after outer substitution"
cat templates/module/src/Modules/ModuleName/Acme.Shop.ModuleName/ModuleNameModule.cs
find templates -type f | sort

echo "=== install inner from the generated repo"
dotnet new uninstall "$WORK/Acme.Shop/templates/module" >/dev/null 2>&1
dotnet new install ./templates/module || exit 1

echo "=== instantiate inner at repo root"
dotnet new s17-module -n Billing --withExample true --allow-scripts yes
echo "--- slnx"
cat Acme.Shop.slnx
echo "--- Api csproj"
cat src/Hosts/Acme.Shop.Api/Acme.Shop.Api.csproj
echo "--- Worker csproj"
cat src/Hosts/Acme.Shop.Worker/Acme.Shop.Worker.csproj
echo "--- generated module"
find src/Modules -type f | sort
cat src/Modules/Billing/Acme.Shop.Billing/BillingModule.cs

echo "=== build"
dotnet build Acme.Shop.slnx -v q -warnaserror

echo "=== cleanup installs"
dotnet new uninstall "$WORK/Acme.Shop/templates/module"
dotnet new uninstall Spike.S17.Templates
