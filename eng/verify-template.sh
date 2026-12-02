#!/usr/bin/env bash
# Packs Boring.Templates, installs it, instantiates the boring template for each switch combination and checks that
# the output builds with warnings as errors, its tests pass and its scripts build.
# Usage: eng/verify-template.sh <work dir outside this repository>
set -u
REPO="$(cd "$(dirname "$0")/.." && pwd)"
W="${1:?work dir outside the repository}"
export DOTNET_CLI_TELEMETRY_OPTOUT=1 DOTNET_NOLOGO=1
rm -rf "$W"; mkdir -p "$W"
fail=0

echo "=== pack"
VER="0.1.0-verify.$(date +%s)"
dotnet pack "$REPO/template/Boring.Templates.csproj" -o "$W/pkg" -p:PackageVersion="$VER" -v q || exit 1
PKG="$W/pkg/Boring.Templates.$VER.nupkg"
echo "templates in the package:"; unzip -l "$PKG" | grep -E "template.config/(template|dotnetcli.host).json"

echo "=== install"
dotnet new uninstall Boring.Templates >/dev/null 2>&1
dotnet new install "$PKG" 2>&1 | grep -E "Success|boring|error" || exit 1

run_case() {
  local name="$1"; shift
  local dir="$W/$name"
  echo; echo "=== case '$name': dotnet new boring -n Acme.Shop $*"
  mkdir -p "$dir" && cd "$dir" || return 1
  if ! dotnet new boring -n Acme.Shop "$@" > new.log 2>&1; then cat new.log; fail=1; return 1; fi
  grep -E "created successfully|Restore succeeded|Post action" new.log
  cd Acme.Shop || return 1
  echo "--- leftover 'Starter' tokens: $(grep -rIl --exclude-dir=bin --exclude-dir=obj 'Starter' . | wc -l)"
  echo "--- files: $(find . -type f -not -path '*/bin/*' -not -path '*/obj/*' | wc -l); workflows files: $(find . -path '*Workflows*' -not -path '*/bin/*' -not -path '*/obj/*' -type f | wc -l)"
  if dotnet build Acme.Shop.slnx -warnaserror -v q > build.log 2>&1; then
    grep -E "Warning\(s\)|Error\(s\)" build.log | tr -s ' ' | tr '\n' ' '; echo
  else
    grep -E " error | warning " build.log | sort -u | head -20; fail=1; return 1
  fi
  if dotnet test --no-build > test.log 2>&1; then
    grep -E "total:|succeeded:|failed:" test.log | tr -s ' ' | tr '\n' ' '; echo
  else
    grep -vE "^\s+at " test.log | tail -30; fail=1; return 1
  fi
  for s in scripts/*.cs; do
    if dotnet build "$s" -v q > script.log 2>&1; then printf '%s ok (%s); ' "$s" "$(file -b "$s" | sed 's/, ASCII text//')"; else cat script.log; fail=1; fi
  done; echo
  dotnet scripts/bootstrap.cs -- --environment dev --what-if 2>&1 | head -1
}

run_case default
run_case no-sample --sample-module false
run_case no-workflows --workflows false
run_case no-ci --ci none
run_case minimal --sample-module false --workflows false --ci none
run_case skip-restore --skip-restore

echo; echo "=== uninstall"
dotnet new uninstall Boring.Templates 2>&1 | grep -E "Success|error"
[ $fail -eq 0 ] && echo "ALL CASES PASSED" || echo "SOME CASES FAILED"
exit $fail
