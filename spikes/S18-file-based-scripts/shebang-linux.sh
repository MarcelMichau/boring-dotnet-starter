#!/usr/bin/env bash
# S18: shebang execution on Linux (run inside WSL/Ubuntu or a Linux CI runner).
# Usage: shebang-linux.sh <windows work dir as a Linux path, e.g. /mnt/c/Users/me/AppData/Local/Temp/boring-s18>
# Installs the .NET SDK pinned by global.json into ~/.dotnet-s18 if `dotnet` isn't on PATH (official dotnet-install.sh).
set -u
WIN="${1:?work dir from eol-check.sh}"
if ! command -v dotnet >/dev/null; then
  if [ ! -x "$HOME/.dotnet-s18/dotnet" ]; then
    curl -sSL https://dot.net/v1/dotnet-install.sh -o /tmp/dotnet-install.sh
    bash /tmp/dotnet-install.sh --version 11.0.100 --install-dir "$HOME/.dotnet-s18" >/dev/null
  fi
  export DOTNET_ROOT="$HOME/.dotnet-s18" PATH="$HOME/.dotnet-s18:$PATH"
fi
export DOTNET_CLI_TELEMETRY_OPTOUT=1 DOTNET_NOLOGO=1
echo "dotnet $(dotnet --version) on $(uname -sr)"
L="$HOME/s18"; rm -rf "$L"; mkdir -p "$L"

echo "### LF + exec bit from git (repo with .gitattributes), run via shebang"
git clone -q "$WIN/origin-with" "$L/with"
cd "$L/with"
ls -l scripts/hello.cs | cut -c1-10
./scripts/hello.cs --what-if --environment prod; echo "exit $?"
echo "--- dotnet's own options after the shebang separator reach the script (--help)"
./scripts/hello.cs --help | head -3

echo "### CRLF copy (what a Windows checkout without the attribute produces)"
cp "$WIN/clone-without/scripts/hello.cs" scripts/hello-crlf.cs; chmod +x scripts/hello-crlf.cs
./scripts/hello-crlf.cs --what-if 2>&1 | head -2; echo "exit ${PIPESTATUS[0]}"

echo "### BOM copy"
printf '\xEF\xBB\xBF' > scripts/hello-bom.cs; cat scripts/hello.cs >> scripts/hello-bom.cs; chmod +x scripts/hello-bom.cs
./scripts/hello-bom.cs --what-if 2>&1 | head -2; echo "exit ${PIPESTATUS[0]}"
rm -f scripts/hello-crlf.cs scripts/hello-bom.cs

echo "### dotnet build scripts/hello.cs (what CI runs)"
dotnet build scripts/hello.cs 2>&1 | tail -2; echo "exit ${PIPESTATUS[0]}"
