#!/usr/bin/env bash
# Runs Stryker.NET mutation testing on the *.Domain projects (#95, test strategy layer 17). The mutation workflow
# (.github/workflows/mutation.yml) calls it once per domain project; run it locally the same way:
#
#   scripts/ci/run-mutation.sh                       # every *.Domain project, one after the other
#   scripts/ci/run-mutation.sh Monitoring Audit      # only these contexts
#   scripts/ci/run-mutation.sh --list                # the contexts that have a Stryker configuration, one per line
#
# Each context's configuration is tests/<Context>.Domain.Tests/stryker-config.json: it mutates <Context>.Domain,
# runs <Context>.Domain.Tests against every mutant and fails below the break threshold of ADR-019 (60 %).
# Stryker.NET is a local tool (.config/dotnet-tools.json); `dotnet tool restore` installs it.
#
# Environment:
#   MUTATION_CONCURRENCY   parallel test runners per Stryker run (default: Stryker's own, about half the cores).
#                          Mutation testing is CPU-heavy: lower it on a shared machine.
#   CONFIGURATION          build configuration (default Release, as in CI).
#
# Output, under artifacts/mutation/<Context>.Domain/ (gitignored): reports/mutation-report.html (the report to read),
# reports/mutation-report.json (the mutation-testing-elements schema) and reports/mutation-report.md.
# Summarize the scores with: python3 scripts/ci/mutation-summary.py artifacts/mutation
#
# Exit code: non-zero when a run fails or a project scores below its break threshold; every requested context runs
# either way. It also fails when a src/Contexts/<Context>/<Context>.Domain project has no Stryker configuration, so a
# new context cannot drop out of mutation testing unnoticed.
set -euo pipefail

usage() {
  echo "Usage: $0 [--list] [Context...]" >&2
  exit 2
}

repo_root="$(cd "$(dirname "${BASH_SOURCE[0]}")/../.." && pwd)"
cd "$repo_root"

configuration="${CONFIGURATION:-Release}"

# The builds Stryker runs swap the *.Domain.Tests projects to the Microsoft Testing Platform build of xUnit v3, which
# Stryker's "mtp" test runner needs (tests/Directory.Build.targets explains why). MSBuild reads the variable as a property.
export CareBridgeMutationTesting=true

configured_contexts() {
  find tests -maxdepth 2 -path 'tests/*.Domain.Tests/stryker-config.json' | LC_ALL=C sort \
    | sed -E 's#^tests/(.+)\.Domain\.Tests/stryker-config\.json$#\1#'
}

# Every domain project needs a configuration.
missing=""
for project in src/Contexts/*/*.Domain/*.Domain.csproj; do
  [ -e "$project" ] || continue
  context="$(basename "$project" .Domain.csproj)"
  if [ ! -f "tests/$context.Domain.Tests/stryker-config.json" ]; then
    missing="$missing $context"
  fi
done
if [ -n "$missing" ]; then
  echo "No Stryker configuration (tests/<Context>.Domain.Tests/stryker-config.json) for:$missing" >&2
  exit 1
fi

if [ "${1:-}" = "--list" ]; then
  configured_contexts
  exit 0
fi
case "${1:-}" in -*) usage ;; esac

if [ $# -gt 0 ]; then
  contexts="$*"
else
  contexts="$(configured_contexts)"
fi

failed=""
for context in $contexts; do
  test_dir="tests/$context.Domain.Tests"
  if [ ! -f "$test_dir/stryker-config.json" ]; then
    echo "Unknown context '$context': $test_dir/stryker-config.json does not exist." >&2
    exit 2
  fi
  output="$repo_root/artifacts/mutation/$context.Domain"
  rm -rf "$output"

  args=(stryker
    --config-file stryker-config.json
    --configuration "$configuration"
    --output "$output"
    --skip-version-check)
  if [ -n "${MUTATION_CONCURRENCY:-}" ]; then
    args+=(--concurrency "$MUTATION_CONCURRENCY")
  fi

  if [ "${GITHUB_ACTIONS:-}" = "true" ]; then
    echo "::group::$context.Domain"
  else
    echo "==> $context.Domain"
  fi
  # Stryker resolves the projects of the configuration from the working directory: the test project's folder.
  if ! (cd "$test_dir" && dotnet "${args[@]}"); then
    failed="$failed $context"
  fi
  if [ "${GITHUB_ACTIONS:-}" = "true" ]; then
    echo "::endgroup::"
  fi
done

if [ -n "$failed" ]; then
  echo "Mutation testing failed (an error, or a score below the break threshold) in:$failed" >&2
  exit 1
fi

echo "Mutation testing passed. Reports: artifacts/mutation/<Context>.Domain/reports/mutation-report.html"
