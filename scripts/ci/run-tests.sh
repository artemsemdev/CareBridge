#!/usr/bin/env bash
# Runs one CI test suite with TRX results and coverage (#44). The CI workflow (.github/workflows/ci.yml) calls it
# once per test job; run it locally to reproduce a job:
#
#   scripts/ci/run-tests.sh unit            # domain, API, acceptance cases, building blocks; Category!=Integration
#   scripts/ci/run-tests.sh architecture    # tests/Architecture.Tests
#   scripts/ci/run-tests.sh contract        # tests/Contracts.Tests
#   scripts/ci/run-tests.sh integration     # Category=Integration and *.Integration.Tests (needs Docker)
#   scripts/ci/run-tests.sh resilience      # tests/Resilience.Tests, Category=Integration (needs Docker; #92)
#   scripts/ci/run-tests.sh apphost         # tests/CareBridge.AppHost.Tests (needs Docker and the Aspire CLI)
#
# Extra arguments go to every 'dotnet test' call (CI passes --no-build after building the solution).
# The configuration is Release unless CONFIGURATION is set. Output, under artifacts/test-results/<suite>/ (gitignored):
#   <TestProject>.trx                 one TRX file per test project
#   <run-id>/coverage.cobertura.xml   one Cobertura file per test project (coverlet collector, coverage.runsettings)
# Summarize the results with: python3 scripts/ci/trx-summary.py artifacts/test-results/<suite>
#
# Test projects are found by name (tests/**/*Tests.csproj, test strategy §5.1), so a new context's
# <Context>.Domain.Tests, .Api.Tests and .Integration.Tests projects are picked up without editing this script.
set -euo pipefail

usage() {
  echo "Usage: $0 unit|architecture|contract|integration|resilience|apphost [dotnet test arguments...]" >&2
  exit 2
}

[ $# -ge 1 ] || usage
suite="$1"
shift

repo_root="$(cd "$(dirname "${BASH_SOURCE[0]}")/../.." && pwd)"
cd "$repo_root"

configuration="${CONFIGURATION:-Release}"
results="artifacts/test-results/$suite"

# Suites that own a whole project, so the other suites leave it out.
dedicated='/(Architecture\.Tests|Contracts\.Tests|CareBridge\.AppHost\.Tests)/'

# The resilience scenarios (#92) take PostgreSQL and the broker away and wait for recovery: they run in their own job,
# in parallel with the integration tests, which leave them out. Their tests without Docker run in the unit suite.
resilience='/Resilience\.Tests/'

all_test_projects() {
  find tests -name '*Tests.csproj' -not -path '*/bin/*' -not -path '*/obj/*' | LC_ALL=C sort
}

case "$suite" in
  unit)
    # Everything that runs without Docker, except the suites with their own job.
    projects="$(all_test_projects | grep -v -E "$dedicated" | grep -v -E '\.Integration\.Tests\.csproj$')"
    ;;
  architecture)
    projects="tests/Architecture.Tests/Architecture.Tests.csproj"
    ;;
  contract)
    projects="tests/Contracts.Tests/Contracts.Tests.csproj"
    ;;
  integration)
    projects="$(all_test_projects | grep -v -E "$dedicated" | grep -v -E "$resilience")"
    ;;
  resilience)
    projects="tests/Resilience.Tests/Resilience.Tests.csproj"
    ;;
  apphost)
    projects="tests/CareBridge.AppHost.Tests/CareBridge.AppHost.Tests.csproj"
    ;;
  *)
    usage
    ;;
esac

# Category filter per project: *.Integration.Tests projects run whole in the integration suite, so a test in them
# without the Integration trait still runs somewhere.
filter_for() {
  case "$suite:$1" in
    unit:*) echo "Category!=Integration" ;;
    integration:*.Integration.Tests.csproj) echo "" ;;
    integration:*) echo "Category=Integration" ;;
    resilience:*) echo "Category=Integration" ;;
    *) echo "" ;;
  esac
}

rm -rf "$results"
mkdir -p "$results"

failed=""
for project in $projects; do
  name="$(basename "$project" .csproj)"
  filter="$(filter_for "$project")"

  args=(test "$project"
    --configuration "$configuration"
    --logger "trx;LogFileName=$name.trx"
    --results-directory "$results"
    --collect "XPlat Code Coverage"
    --settings coverage.runsettings)
  if [ -n "$filter" ]; then
    args+=(--filter "$filter")
  fi

  # Collapsible log section per project in GitHub Actions; a plain header elsewhere.
  if [ "${GITHUB_ACTIONS:-}" = "true" ]; then
    echo "::group::$name${filter:+ ($filter)}"
  else
    echo "==> $name${filter:+ ($filter)}"
  fi
  if ! dotnet "${args[@]}" "$@"; then
    failed="$failed $name"
  fi
  if [ "${GITHUB_ACTIONS:-}" = "true" ]; then
    echo "::endgroup::"
  fi
done

if [ -n "$failed" ]; then
  echo "Test suite '$suite' failed in:$failed" >&2
  exit 1
fi

echo "Test suite '$suite' passed. Results: $results"
