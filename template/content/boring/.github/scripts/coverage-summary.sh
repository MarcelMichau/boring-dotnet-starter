#!/usr/bin/env bash
# Adds a coverage summary of artifacts/coverage to the job summary (reported, not gated: design-testing.md).
#   .github/scripts/coverage-summary.sh "<title>"
set -euo pipefail
shopt -s nullglob globstar
reports=(artifacts/coverage/**/*.cobertura.xml)
if [ ${#reports[@]} -eq 0 ]; then echo "No coverage reports."; exit 0; fi
dotnet reportgenerator "-reports:$(IFS=';'; echo "${reports[*]}")" -targetdir:artifacts/coverage-report \
  -reporttypes:MarkdownSummaryGithub "-title:$1" -assemblyfilters:-*Tests*\;-*.Testing\;-*.TestAppHost
cat artifacts/coverage-report/SummaryGithub.md >> "$GITHUB_STEP_SUMMARY"
