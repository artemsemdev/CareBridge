#!/usr/bin/env bash
# Runs every migration job of an environment once and waits for each to succeed (#59). The deploy workflow calls it
# after 'scripts/azure/deploy.sh <env> --migration-jobs' has provisioned the jobs with the new migrator images and
# before the full deployment gives the apps their new revisions, so an app never runs against a schema it does not
# know. A job that fails, stops or times out fails the script, and the deployment stops before any app changes.
#
#   scripts/azure/run-migration-jobs.sh <resource-group> [--timeout <seconds>] [--dry-run]
#   scripts/azure/run-migration-jobs.sh --list
#
#   --list       print the migration jobs (one per line) and exit
#   --timeout    how long to wait for each job execution, in seconds (default 900, the jobs' replicaTimeout)
#   --dry-run    print the 'az containerapp job start' calls instead of making them; wait for nothing
#
# The jobs are the AppHost's migrators (PublishAsMigrationJob in src/AppHost/CareBridge.Hosting): every module in
# infra/azure that declares a 'Microsoft.App/jobs' resource and is named '*-migrator'. The other job, 'demo-reset' (#99,
# the synthetic data generator), is never started by a deployment: an operator starts it by hand (docs/deployment/azure.md,
# "Demo reset"). infra/azure is the AppHost's own output, kept identical by the azure-infra drift check, and every
# environment has the same jobs, so the list holds for dev and demo.
#
# Environment:
#   AZ                   the Azure CLI to run (default: az); the tests point it at a fake (scripts/azure/tests)
#   POLL_INTERVAL        seconds between status checks (default 10)
#
# Requires the Azure CLI with the containerapp extension, signed in (azure/login with OIDC in CI). The identity needs
# Microsoft.App/jobs/start/action and read on the jobs; Owner or Contributor on the resource group includes both.
#
# Status: a reference for your own subscription. This project does not deploy to Azure, so the script has never run
# against it (out of scope); it is tested against a fake 'az' (scripts/azure/tests/cd-scripts.test.sh). See
# docs/deployment/azure.md, "How it is verified locally".
set -euo pipefail

usage() {
  echo "Usage: $0 <resource-group> [--timeout <seconds>] [--dry-run] | $0 --list" >&2
  exit 2
}

repo_root="$(cd "$(dirname "${BASH_SOURCE[0]}")/../.." && pwd)"
az_cli="${AZ:-az}"
poll_interval="${POLL_INTERVAL:-10}"

# The migration jobs, in a stable order: the '*-migrator' jobs only, never the manual demo-reset job.
list_jobs() {
  local file name
  while IFS= read -r file; do
    name="$(basename "$(dirname "$file")")"
    case "$name" in
      *-migrator) echo "$name" ;;
    esac
  done < <(grep -l -E "^resource [A-Za-z0-9_]+ 'Microsoft\.App/jobs@" "$repo_root"/infra/azure/*/*.bicep 2>/dev/null | LC_ALL=C sort)
}

[ $# -ge 1 ] || usage
if [ "$1" = "--list" ]; then
  [ $# -eq 1 ] || usage
  list_jobs
  exit 0
fi

resource_group="$1"
shift
timeout_seconds=900
dry_run=false
while [ $# -gt 0 ]; do
  case "$1" in
    --timeout)
      [ $# -ge 2 ] || usage
      timeout_seconds="$2"
      shift 2
      ;;
    --dry-run)
      dry_run=true
      shift
      ;;
    *) usage ;;
  esac
done
case "$timeout_seconds" in
  '' | *[!0-9]*) usage ;;
esac

jobs=()
while IFS= read -r job; do
  jobs+=("$job")
done < <(list_jobs)

if [ ${#jobs[@]} -eq 0 ]; then
  echo "No migration jobs in infra/azure; nothing to run."
  exit 0
fi

summary() {
  if [ -n "${GITHUB_STEP_SUMMARY:-}" ]; then
    echo "$1" >>"$GITHUB_STEP_SUMMARY"
  fi
}

summary "### Migration jobs"
summary ""
summary "| Job | Execution | Result |"
summary "|---|---|---|"

for job in "${jobs[@]}"; do
  if [ "$dry_run" = true ]; then
    echo "DRY-RUN: $az_cli containerapp job start --name $job --resource-group $resource_group"
    continue
  fi

  echo "Starting migration job $job in $resource_group..."
  execution="$("$az_cli" containerapp job start --name "$job" --resource-group "$resource_group" --query name --output tsv)"
  if [ -z "$execution" ]; then
    echo "::error::az containerapp job start returned no execution name for $job." >&2
    exit 1
  fi
  echo "Execution $execution started; waiting up to $timeout_seconds s."

  deadline=$((SECONDS + timeout_seconds))
  while :; do
    status="$("$az_cli" containerapp job execution show --name "$job" --resource-group "$resource_group" \
      --job-execution-name "$execution" --query properties.status --output tsv)"
    case "$status" in
      Succeeded)
        echo "Migration job $job succeeded ($execution)."
        summary "| \`$job\` | \`$execution\` | Succeeded |"
        break
        ;;
      Failed | Stopped | Degraded)
        echo "::error::Migration job $job ended with status $status (execution $execution). No app was changed." >&2
        echo "Logs: az containerapp job logs show --name $job --resource-group $resource_group --execution $execution" >&2
        summary "| \`$job\` | \`$execution\` | **$status** |"
        exit 1
        ;;
      *)
        if [ "$SECONDS" -ge "$deadline" ]; then
          echo "::error::Migration job $job did not finish within $timeout_seconds s (status: ${status:-unknown})." >&2
          summary "| \`$job\` | \`$execution\` | **timed out** |"
          exit 1
        fi
        sleep "$poll_interval"
        ;;
    esac
  done
done
