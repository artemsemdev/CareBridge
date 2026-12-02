#!/usr/bin/env bash
# Runs the .NET test suites with coverage and builds an HTML report and a Cobertura summary (#43).
#
#   scripts/test-coverage.sh                                  # everything; integration tests need Docker
#   scripts/test-coverage.sh --filter "Category!=Integration" # without Docker-dependent tests
#
# Extra arguments are passed to 'dotnet test'. Output, all under artifacts/coverage/ (gitignored):
#   raw/<run>/coverage.cobertura.xml   one Cobertura file per test project (coverlet collector)
#   report/index.html                  HTML report (ReportGenerator)
#   report/Cobertura.xml               merged Cobertura report, for CI coverage summaries
#   report/Summary.txt                 text summary, also printed at the end
# See docs/testing/how-to-write-tests.md, "Coverage".
set -euo pipefail

repo_root="$(cd "$(dirname "${BASH_SOURCE[0]}")/.." && pwd)"
cd "$repo_root"

out="artifacts/coverage"
rm -rf "$out"
mkdir -p "$out"

dotnet tool restore >/dev/null

dotnet test CareBridge.slnx \
  --collect "XPlat Code Coverage" \
  --settings coverage.runsettings \
  --results-directory "$out/raw" \
  "$@"

dotnet tool run reportgenerator \
  "-reports:$out/raw/**/coverage.cobertura.xml" \
  "-targetdir:$out/report" \
  "-reporttypes:Html;Cobertura;TextSummary;MarkdownSummaryGithub" \
  "-title:CareBridge" \
  "-verbosity:Warning"

echo
cat "$out/report/Summary.txt"
echo
echo "HTML report: $out/report/index.html"
