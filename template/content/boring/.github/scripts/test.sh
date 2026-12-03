#!/usr/bin/env bash
# Runs each test project (already built) on Microsoft.Testing.Platform with Cobertura coverage into artifacts/coverage.
# Every project runs even when an earlier one fails; the script fails if any did.
#   .github/scripts/test.sh tests/Starter.ArchitectureTests tests/Modules/*/*.Tests
set -uo pipefail
failed=0
for project in "$@"; do
  echo "::group::$project"
  dotnet test --project "$project" --no-build --coverage --coverage-output-format cobertura \
    --results-directory "artifacts/coverage/$(basename "$project")" || failed=1
  echo "::endgroup::"
done
exit $failed
