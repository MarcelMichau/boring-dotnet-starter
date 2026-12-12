#!/usr/bin/env bash
set -u
REPO="$(cd "$(dirname "$0")/.." && pwd)"
W="$(realpath -m "${VERIFY_DIR:-${XDG_CACHE_HOME:-$HOME/.cache}/boring-verify}")"
case "$W" in
  /|"$HOME"|"$REPO"|"$REPO"/*) echo "VERIFY_DIR must be a dedicated directory outside the repository (got '$W')"; exit 2 ;;
esac
case "$REPO" in "$W"/*) echo "VERIFY_DIR must not contain the repository (got '$W')"; exit 2 ;; esac
CASES=("$@")
[ ${#CASES[@]} -eq 0 ] && CASES=(default no-sample no-workflows no-ci minimal skip-restore modules orders-modules)
export DOTNET_CLI_TELEMETRY_OPTOUT=1 DOTNET_NOLOGO=1
echo "=== work dir $W (replacing any previous run)"
rm -rf "$W"; mkdir -p "$W" || exit 1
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

add_modules() {
  local name_of_case="$1"; shift
  local modules=("$@")
  dotnet new uninstall "$PWD/templates/module" >/dev/null 2>&1
  dotnet new install ./templates/module > module-install.log 2>&1 || { cat module-install.log; return 1; }
  for spec in "${modules[@]}"; do
    local name="${spec%%:*}" extra=()
    [ "$spec" != "$name" ] && extra=(--with-example)
    if ! dotnet new boring-module -n "$name" "${extra[@]}" --allow-scripts yes > "module-$name.log" 2>&1; then cat "module-$name.log"; return 1; fi
    grep -qE "added to the solution" "module-$name.log" && grep -c "added to the project" "module-$name.log" | sed "s/^/--- $name: catalog references added: /"
    grep -qF "new Acme.Shop.$name.${name}Module()," "module-$name.log" \
      || { echo "--- $name: the printed instructions lack the catalog line"; cat "module-$name.log"; return 1; }
    python3 - "$VER" "$name" "${#extra[@]}" <<'PY' || return 1
import json, sys
version, name, example = sys.argv[1], sys.argv[2], sys.argv[3] != "0"
record = json.load(open(f"src/Modules/{name}/.boring-module.json"))
commit = record.pop("commit", "")
expected = {"package": "Boring.Templates", "template": "boring-module", "version": version, "name": name, "switches": {"withExample": example}}
if record != expected or len(commit) != 40:
    sys.exit(f"--- {name}/.boring-module.json is {json.dumps(record | {'commit': commit})}, expected {json.dumps(expected)} and a commit SHA")
print(f"--- {name}/.boring-module.json: {version} at {commit[:7]}, withExample {str(example).lower()}")
PY
    python3 "$REPO/eng/register-module.py" . Acme.Shop "$name" || return 1
  done
  dotnet new uninstall "$PWD/templates/module" >/dev/null 2>&1
  if [ "$name_of_case" = orders-modules ]; then add_billing_consumer || return 1; fi
  # The hosts' lock files gain the new projects, as on a developer's machine (CI=true restores in locked mode).
  dotnet restore Acme.Shop.slnx -p:RestoreLockedMode=false -v q > module-restore.log 2>&1 || { tail -20 module-restore.log; return 1; }
  dotnet build Acme.Shop.slnx -v q > module-build.log 2>&1 || { grep -E " error " module-build.log | sort -u | head -20; return 1; }
  UPDATE_SNAPSHOTS=1 dotnet test --project tests/Acme.Shop.ContractTests --no-build > module-contracts.log 2>&1 || { tail -30 module-contracts.log; return 1; }
}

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

check_missing_registration() {
  local name="$1"
  local file="src/Modules/Acme.Shop.Modules/ModuleCatalog.cs"
  local module="Acme.Shop.$name.${name}Module"
  local probe="new $module(),"
  (
    local backup
    backup=$(mktemp "${file}.XXXXXX") || exit 1
    cp -p "$file" "$backup" || exit 1
    trap 'mv -f "$backup" "$file" && touch "$file" || exit 1' EXIT
    trap 'exit 130' INT
    trap 'exit 143' TERM
    if [ "$(grep -cF "$probe" "$backup")" != 1 ]; then
      echo "--- expected exactly one '$probe' in $file"
      exit 1
    fi
    grep -vF "$probe" "$backup" > "$file" || exit 1
    if dotnet test --project tests/Acme.Shop.ArchitectureTests -- --filter 'FullyQualifiedName~ModuleCatalog_ListsEveryModule_ExactlyOnce' > missing.log 2>&1; then
      echo "--- removing '$probe' did not fail the module catalog test"
      exit 1
    fi
    if ! grep -F -- "- $module isn't in ModuleCatalog.All." missing.log; then
      echo "--- expected the missing registration diagnostic for $module"
      cat missing.log
      exit 1
    fi
  ) || return 1
  dotnet build Acme.Shop.slnx -v q > missing-rebuild.log 2>&1 || { tail -20 missing-rebuild.log; return 1; }
}

check_sql_owner() {
  local root=$1 owner
  owner=$(grep -ril --include='*.bicep' 'db_owner' "$root") || {
    echo "--- cannot find a db_owner grant under $root"
    return 1
  }
  if [[ "$owner" == *$'\n'* ]]; then
    echo "--- multiple db_owner modules under $root: $owner"
    return 1
  fi
  awk -v path="'${owner#"$root"/}'" '
    { sub(/\r$/, "") }
    $1 == "module" { selected = ($3 == path); references += selected }
    selected && $1 == "principalId:" && $2 == "migrations_identity.outputs.principalId" { migrations++ }
    END { exit (references != 1 || migrations != 1) }
  ' "$root/main.bicep" || {
    echo "--- cannot verify that $owner is bound only to the migrations identity in $root/main.bicep"
    return 1
  }
}

check_infra() {
  local env
  local client=()
  [ -d src/Modules/Orders ] && client=(Entra__Environments__Prod__PreAuthorizedClients__0__AppId=11111111-2222-3333-4444-555555555555 Entra__Environments__Prod__PreAuthorizedClients__0__Scopes__0=Orders.Read)
  for env in dev prod; do
    local extra=()
    [ "$env" = prod ] && extra=("${client[@]}")
    env "${extra[@]}" dotnet aspire publish --environment "$env" --output-path "artifacts/publish/$env" --non-interactive > "publish-$env.log" 2>&1 || { tail -20 "publish-$env.log"; return 1; }
    check_sql_owner "artifacts/publish/$env" || return 1
  done
  if [ ${#client[@]} -gt 0 ]; then
    grep -q '"appId":"11111111-2222-3333-4444-555555555555","scopes":\["Orders.Read"\]' artifacts/publish/prod/main.bicep \
      && echo "--- prod pre-authorizes the configured client for Orders.Read" || { echo "--- prod has no pre-authorized client"; return 1; }
  fi
  local host
  for host in Api Worker MigrationService; do
    CI=true dotnet publish "src/Hosts/Acme.Shop.$host" --os linux --arch x64 -c Release -t:PublishContainer \
      -p:ContainerArchiveOutputPath="$PWD/artifacts/images/$host.tar.gz" > "image-$host.log" 2>&1 \
      || { grep -E "error" "image-$host.log" | sort -u | head -20; return 1; }
  done
  echo "--- linux-x64 images built in locked mode (Api, Worker, MigrationService)"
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

check_provenance() {
  python3 - "$VER" "$@" <<'PY'
import json, sys
version, args = sys.argv[1], sys.argv[2:]
option = lambda name, default: args[args.index(name) + 1] if name in args else default
expected = {
    "package": "Boring.Templates", "template": "boring", "version": version, "name": "Acme.Shop",
    "switches": {
        "sampleModule": option("--sample-module", "true") == "true",
        "workflows": option("--workflows", "true") == "true",
        "ci": option("--ci", "github"),
    },
}
actual = json.load(open(".boring.json"))
commit = actual.pop("commit", "")
if actual != expected or len(commit) != 40:
    sys.exit(f"--- .boring.json is {json.dumps(actual | {'commit': commit})}, expected {json.dumps(expected)} and a commit SHA")
print(f"--- .boring.json: {version} at {commit[:7]}, switches {json.dumps(expected['switches'])}")
PY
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
  check_provenance "$@" || return 1
  git init -q && git add -A && git -c user.name=verify -c user.email=verify@example.invalid commit -qm generated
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
    grep -vE "^\s+at " test.log | grep -m1 -A60 "StartupFailedException"
    grep -vE "^\s+at " test.log | tail -30; return 1
  fi
  if [ ${#modules[@]} -gt 0 ]; then check_missing_registration "${modules[0]%%:*}" || return 1; fi
  for s in scripts/*.cs; do
    if dotnet build "$s" -v q > script.log 2>&1; then printf '%s ok (%s); ' "$s" "$(file -b "$s" | sed 's/, ASCII text//')"; else cat script.log; return 1; fi
  done; echo
  local fake="--subscription 00000000-0000-0000-0000-000000000001 --tenant 00000000-0000-0000-0000-000000000002"
  bash .config/restore-tools.sh > tools.log 2>&1 || { cat tools.log; return 1; }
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
