#!/usr/bin/env bash
# Local-only portability probe. Leaves all generated output in a new temporary directory.
set -euo pipefail
REPO="$(cd "$(dirname "$0")/../.." && pwd)"
SOURCE="${1:?Pass a clean FSG checkout at d29f50a03cf8a9e01aab4528fb15184069ba5d77}"
SOURCE="$(cd "$SOURCE" && pwd)"
MODE="${2:-domain}"
TEMPLATE_SOURCE="$(cd "${3:-$REPO}" && pwd)"
if [[ "$MODE" != domain && "$MODE" != http && "$MODE" != ui && "$MODE" != ui-sql ]]; then
  echo "Mode must be domain, http, ui or ui-sql" >&2
  exit 2
fi
SQL_ENGINE="${FSG_SPIKE_SQL_ENGINE:-sql-server}"
if [[ "$MODE" == http || "$MODE" == ui-sql ]]; then
  case "$SQL_ENGINE" in
    sql-server)
      docker run --rm --network none --platform linux/amd64 --entrypoint /bin/true mcr.microsoft.com/mssql/server:2022-latest || {
        echo "SQL Server mode needs a Docker host capable of running the linux/amd64 image." >&2
        exit 1
      }
      ;;
    azure-sql) docker info --format '{{.Architecture}}' ;;
    *) echo "FSG_SPIKE_SQL_ENGINE must be sql-server or azure-sql" >&2; exit 2 ;;
  esac
fi
WORK="$(mktemp -d "${TMPDIR:-/tmp}/boring-fsg-fit.XXXXXXXX")"
echo "Experiment output: $WORK"
dotnet pack "$TEMPLATE_SOURCE/template/Boring.Templates.csproj" -o "$WORK/pkg" -p:PackageVersion=0.1.0-fsg-fit -v q
dotnet new install "$WORK/pkg/Boring.Templates.0.1.0-fsg-fit.nupkg" --debug:custom-hive "$WORK/hive"
dotnet new boring -n SurveyFit -o "$WORK/app" --sample-module false --workflows false --ci none --skip-restore --debug:custom-hive "$WORK/hive"
cd "$WORK/app"
dotnet new install ./templates/module --debug:custom-hive "$WORK/hive"
dotnet new boring-module -n Surveys --allow-scripts yes --debug:custom-hive "$WORK/hive"
python3 "$TEMPLATE_SOURCE/eng/register-module.py" . SurveyFit Surveys
python3 "$REPO/spikes/fsg-template-fit/import-domain.py" "$SOURCE" "$WORK/app"
if [[ "$MODE" != domain ]]; then
  python3 "$REPO/spikes/fsg-template-fit/wire-slice.py" "$WORK/app"
fi
if [[ "$MODE" == ui || "$MODE" == ui-sql ]]; then
  python3 "$REPO/spikes/fsg-template-fit/wire-ui.py" "$SOURCE" "$WORK/app"
fi
if [[ "$MODE" != domain ]]; then
  dotnet tool restore --disable-parallel
  dotnet build src/Modules/Surveys/SurveyFit.Surveys --disable-build-servers -v q
  dotnet ef migrations add AddSurveyDomain --project src/Modules/Surveys/SurveyFit.Surveys --output-dir Persistence/Migrations --no-build
fi
if [[ "$SQL_ENGINE" == azure-sql && ( "$MODE" == http || "$MODE" == ui-sql ) ]]; then
  python3 "$REPO/spikes/fsg-template-fit/wire-azure-sql.py" "$WORK/app"
fi
dotnet build SurveyFit.slnx --disable-build-servers -v q
dotnet test --project tests/Modules/Surveys/SurveyFit.Surveys.Tests --no-build
dotnet test --project tests/SurveyFit.ArchitectureTests --no-build
if [[ "$MODE" == http || "$MODE" == ui-sql ]]; then
  dotnet test --project tests/Modules/Surveys/SurveyFit.Surveys.IntegrationTests --no-build
fi
if [[ "$MODE" != domain ]]; then
  UPDATE_SNAPSHOTS=1 dotnet test --project tests/SurveyFit.ContractTests --no-build
fi
if [[ "$MODE" == ui || "$MODE" == ui-sql ]]; then
  (
    cd client
    npm ci --no-audit --no-fund
    VITE_APP_VERSION=survey-fit-spike npm run build
    VITE_APP_VERSION=survey-fit-spike npm test -- --run
  )
  args=("$WORK/app/client")
  if [[ "$MODE" == ui-sql ]]; then
    args+=(--sql)
  fi
  dotnet run --project tests/SurveyFit.UiSpike -- "${args[@]}"
fi
