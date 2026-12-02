#!/usr/bin/env bash
# Enforces the architecture skip policy (test strategy §4.4, #44):
#   - while src/Contexts holds no context project, the per-context architecture tests have no data and are skipped;
#     that is allowed until the first context arrives (M3);
#   - once a context exists, every architecture test must run: a skipped test fails CI, because a skipped rule
#     checks nothing.
#
#   scripts/ci/run-tests.sh architecture && scripts/ci/check-architecture-skips.sh
#
# Reads the TRX files that scripts/ci/run-tests.sh writes to artifacts/test-results/architecture (or the folder
# given as the first argument).
set -euo pipefail

repo_root="$(cd "$(dirname "${BASH_SOURCE[0]}")/../.." && pwd)"
cd "$repo_root"

results="${1:-artifacts/test-results/architecture}"

# The same layout the architecture tests scan: src/Contexts/<Context>/<Project>/<Project>.csproj.
contexts="$(find src/Contexts -mindepth 3 -maxdepth 3 -name '*.csproj' | wc -l | tr -d ' ')"

if [ "$contexts" -eq 0 ]; then
  echo "src/Contexts has no context project yet: skipped per-context architecture tests are allowed until M3."
  exit 0
fi

if ! python3 -I scripts/ci/trx-summary.py --fail-on-skipped "$results" > /dev/null; then
  message="src/Contexts has $contexts context project(s), so no architecture test may be skipped. See the job summary for the skipped tests and docs/testing/test-strategy.md section 4.4."
  if [ "${GITHUB_ACTIONS:-}" = "true" ]; then
    echo "::error title=Architecture skip policy::$message"
  else
    echo "$message" >&2
  fi
  exit 1
fi

echo "src/Contexts has $contexts context project(s) and no architecture test was skipped."
