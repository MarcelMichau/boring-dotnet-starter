#!/usr/bin/env bash
# Packs Boring.Templates, installs it, instantiates the boring template for each switch combination and checks that
# the output builds with warnings as errors, its tests pass and its scripts build and plan (--what-if). The module
# cases also add modules with the generated boring-module template, register them and run everything again.
#
# Usage: eng/verify-template.sh <work dir outside this repository> [case ...]
#   Cases: default no-sample no-workflows no-ci minimal skip-restore modules orders-modules (default: all).
#   VERIFY_INFRA=1 also runs `aspire publish` for dev and prod with PSRule for Azure over each (needs pwsh with the
#   PSRule and PSRule.Rules.Azure modules), and actionlint over the GitHub workflows (needs actionlint or Docker).
set -u
REPO="$(cd "$(dirname "$0")/.." && pwd)"
W="${1:?work dir outside the repository}"; shift
CASES=("$@")
[ ${#CASES[@]} -eq 0 ] && CASES=(default no-sample no-workflows no-ci minimal skip-restore modules orders-modules)
export DOTNET_CLI_TELEMETRY_OPTOUT=1 DOTNET_NOLOGO=1
rm -rf "$W"; mkdir -p "$W"
fail=0
failed_cases=()

echo "=== pack"
VER="0.1.0-verify.$(date +%s)"
dotnet pack "$REPO/template/Boring.Templates.csproj" -o "$W/pkg" -p:PackageVersion="$VER" -v q || exit 1
PKG="$W/pkg/Boring.Templates.$VER.nupkg"
echo "templates in the package:"; unzip -l "$PKG" | grep -E "template.config/(template|dotnetcli.host).json"

echo "=== install"
dotnet new uninstall Boring.Templates >/dev/null 2>&1
dotnet new install "$PKG" 2>&1 | grep -E "Success|boring|error" || exit 1

case_failed() { fail=1; failed_cases+=("$1"); }

# Adds Billing (with the example feature) and, unless told otherwise, Inventory with the generated module template,
# applies the catalog line it printed, and accepts the new OpenAPI document.
add_modules() {
  local name_of_case="$1"; shift
  local modules=("$@")
  dotnet new uninstall "$PWD/templates/module" >/dev/null 2>&1
  if [ "$name_of_case" = orders-modules ]; then add_billing_consumer || return 1; fi
  dotnet new install ./templates/module > module-install.log 2>&1 || { cat module-install.log; return 1; }
  for spec in "${modules[@]}"; do
    local name="${spec%%:*}" extra=()
    [ "$spec" != "$name" ] && extra=(--with-example)
    if ! dotnet new boring-module -n "$name" "${extra[@]}" --allow-scripts yes > "module-$name.log" 2>&1; then cat "module-$name.log"; return 1; fi
    grep -qE "added to the solution" "module-$name.log" && grep -c "added to the project" "module-$name.log" | sed "s/^/--- $name: catalog references added: /"
    # The printed catalog line must be the one register-module.py applies.
    grep -qF "new Acme.Shop.$name.${name}Module()," "module-$name.log" \
      || { echo "--- $name: the printed instructions lack the catalog line"; cat "module-$name.log"; return 1; }
    python3 "$REPO/eng/register-module.py" . Acme.Shop "$name" || return 1
  done
  dotnet new uninstall "$PWD/templates/module" >/dev/null 2>&1
  # The hosts' lock files gain the new projects, as on a developer's machine (CI=true restores in locked mode).
  dotnet restore Acme.Shop.slnx -p:RestoreLockedMode=false -v q > module-restore.log 2>&1 || { tail -20 module-restore.log; return 1; }
  dotnet build Acme.Shop.slnx -v q > module-build.log 2>&1 || { grep -E " error " module-build.log | sort -u | head -20; return 1; }
  UPDATE_SNAPSHOTS=1 dotnet test --project tests/Acme.Shop.ContractTests --no-build > module-contracts.log 2>&1 || { tail -30 module-contracts.log; return 1; }
}

# Exercise a generated consumer referencing only the publisher's Contracts project.
add_billing_consumer() {
  local billing="src/Modules/Billing/Acme.Shop.Billing"
  local fixture="$REPO/eng/fixtures/orders-modules"
  dotnet reference add src/Modules/Orders/Acme.Shop.Orders.Contracts/Acme.Shop.Orders.Contracts.csproj \
    --project "$billing/Acme.Shop.Billing.csproj" > billing-reference.log 2>&1 || { cat billing-reference.log; return 1; }
  mkdir -p "$billing/IntegrationEvents" || return 1
  cp "$fixture/RecordPlacedOrder.cs" "$billing/IntegrationEvents/" || return 1
  cp "$fixture/OrderMessagingTests.Billing.cs" tests/Acme.Shop.SystemTests/ || return 1
  python3 - "$billing/BillingModule.cs" <<'PY'
from pathlib import Path
import sys

module = Path(sys.argv[1])
source = module.read_text(encoding="utf-8-sig")
declaration = 'Subscriptions: []'
if source.count(declaration) != 1:
    raise SystemExit(f"Expected exactly one empty subscription declaration in {module}")
source = ("using Acme.Shop.Billing.IntegrationEvents;\n"
          "using Acme.Shop.Orders.Contracts.IntegrationEvents;\n" + source)
module.write_text(source.replace(declaration, '''Subscriptions:
        [
            new SubscriptionDescription(Topic: "orders", Name: "billing",
                Consumers: [IntegrationEventConsumer.For<OrderPlacedV1, RecordPlacedOrder, BillingDbContext>()]),
        ]'''), encoding="utf-8", newline="\n")
PY
}

# A missing catalog line fails the architecture tests with a message naming it (design-template.md).
check_missing_registration() {
  local name="$1"
  local file="src/Modules/Acme.Shop.Modules/ModuleCatalog.cs" probe="new Acme.Shop.$name.${name}Module(),"
  cp "$file" "$file.bak"
  grep -vF "$probe" "$file.bak" > "$file"
  if dotnet test --project tests/Acme.Shop.ArchitectureTests > missing.log 2>&1; then
    echo "--- removing '$probe' from $file did not fail the architecture tests"; mv "$file.bak" "$file"; return 1
  fi
  grep -F "isn't in ModuleCatalog.All" missing.log | head -1 | sed 's/^ *- */--- missing line caught: /' | cut -c1-170
  mv "$file.bak" "$file"; touch "$file"   # newer than the build, so the next build sees the restored file
  dotnet build Acme.Shop.slnx -v q > /dev/null 2>&1
}

check_infra() {
  local env
  for env in dev prod; do
    dotnet aspire publish --environment "$env" --output-path "artifacts/publish/$env" --non-interactive > "publish-$env.log" 2>&1 || { tail -20 "publish-$env.log"; return 1; }
  done
  if [ -f .ps-rule/analyse.ps1 ]; then
    for env in dev prod; do
      pwsh -NoProfile -File .ps-rule/analyse.ps1 -Environment "$env" -PublishPath "artifacts/publish/$env" -SarifPath "artifacts/ps-rule/$env.sarif" > "psrule-$env.log" 2>&1 \
        || { grep -E "FAIL|Fail|error" "psrule-$env.log" | head -20; return 1; }
      printf 'PSRule %s passed (%s); ' "$env" "$(grep -oE 'Analysing [0-9]+ resources' "psrule-$env.log")"
    done; echo
  else
    echo "--- aspire publish dev and prod ok (no PSRule config with --ci none)"
  fi
  if [ -d .github/workflows ]; then
    if command -v actionlint > /dev/null; then actionlint > actionlint.log 2>&1
    else docker run --rm -v "$PWD:/repo" -w /repo rhysd/actionlint:1.7.12 > actionlint.log 2>&1; fi \
      && echo "--- actionlint clean" || { cat actionlint.log; return 1; }
  fi
}

run_case() {
  local name="$1"; shift
  local modules=()
  case "$name" in
    modules) modules=(Billing:example Inventory) ;;
    orders-modules) modules=(Billing:example) ;;
  esac
  local dir="$W/$name"
  echo; echo "=== case '$name': dotnet new boring -n Acme.Shop $*${modules[*]:+, then boring-module ${modules[*]}}"
  mkdir -p "$dir" && cd "$dir" || return 1
  if ! dotnet new boring -n Acme.Shop "$@" > new.log 2>&1; then cat new.log; return 1; fi
  grep -E "created successfully|Restore succeeded|Post action" new.log
  cd Acme.Shop || return 1
  git init -q && git add -A && git -c user.name=verify -c user.email=verify@example.invalid commit -qm generated   # a repo, as after cloning
  echo "--- leftover 'Starter' tokens: $(grep -rIl --exclude-dir=bin --exclude-dir=obj --exclude-dir=.git 'Starter' . | wc -l)"
  echo "--- files: $(git ls-files | wc -l); workflows files: $(git ls-files | grep -c Workflows)"
  if [ ${#modules[@]} -gt 0 ]; then add_modules "$name" "${modules[@]}" || return 1; fi
  if dotnet build Acme.Shop.slnx -warnaserror -v q > build.log 2>&1; then
    grep -E "Warning\(s\)|Error\(s\)" build.log | tr -s ' ' | tr '\n' ' '; echo
  else
    grep -E " error | warning " build.log | sort -u | head -20; return 1
  fi
  if dotnet test --no-build > test.log 2>&1; then
    grep -E "total:|succeeded:|failed:" test.log | tail -3 | tr -s ' ' | tr '\n' ' '; echo
  else
    grep -vE "^\s+at " test.log | tail -30; return 1
  fi
  if [ ${#modules[@]} -gt 0 ]; then check_missing_registration "${modules[0]%%:*}" || return 1; fi
  for s in scripts/*.cs; do
    if dotnet build "$s" -v q > script.log 2>&1; then printf '%s ok (%s); ' "$s" "$(file -b "$s" | sed 's/, ASCII text//')"; else cat script.log; return 1; fi
  done; echo
  # The scripts' planning paths, with fake IDs: no Azure or GitHub calls (bootstrap runs aspire publish for the roles).
  local fake="--subscription 00000000-0000-0000-0000-000000000001 --tenant 00000000-0000-0000-0000-000000000002"
  dotnet tool restore > tools.log 2>&1 || dotnet tool restore > tools.log 2>&1 || { cat tools.log; return 1; }
  dotnet scripts/bootstrap.cs -- --environment dev $fake --location westeurope --oidc-subject repo:acme/shop:environment:dev --what-if > bootstrap.log 2>&1 \
    && grep -E "roles the AppHost grants|What-if" bootstrap.log | cut -c1-90 || { cat bootstrap.log; return 1; }
  dotnet scripts/teardown.cs -- --environment prod $fake --what-if > teardown.log 2>&1 && grep -E "What-if" teardown.log || { cat teardown.log; return 1; }
  dotnet scripts/dev-token.cs -- --role Orders.Read.All --what-if > dev-token.log 2>&1 && grep -cE "user-jwts create" dev-token.log | sed 's/^/dev-token what-if lines: /' || { cat dev-token.log; return 1; }
  if [ "${VERIFY_INFRA:-0}" = 1 ]; then check_infra || return 1; fi
}

for c in "${CASES[@]}"; do
  case "$c" in
    default) run_case "$c" ;;
    no-sample) run_case "$c" --sample-module false ;;
    no-workflows) run_case "$c" --workflows false ;;
    no-ci) run_case "$c" --ci none ;;
    minimal) run_case "$c" --sample-module false --workflows false --ci none ;;
    skip-restore) run_case "$c" --skip-restore ;;
    modules) run_case "$c" --sample-module false ;;
    orders-modules) run_case "$c" --workflows false ;;
    *) echo "Unknown case '$c'"; false ;;
  esac || case_failed "$c"
done

echo; echo "=== uninstall"
dotnet new uninstall Boring.Templates 2>&1 | grep -E "Success|error"
[ $fail -eq 0 ] && echo "ALL CASES PASSED (${CASES[*]})" || echo "FAILED CASES: ${failed_cases[*]}"
exit $fail
