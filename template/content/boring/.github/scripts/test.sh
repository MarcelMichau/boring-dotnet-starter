#!/usr/bin/env bash
set -uo pipefail
failed=0
for project in "$@"; do
  echo "::group::$project"
  dotnet test --project "$project" --no-build --coverage --coverage-output-format cobertura \
    --results-directory "artifacts/coverage/$(basename "$project")" || failed=1
  echo "::endgroup::"
done
exit $failed
