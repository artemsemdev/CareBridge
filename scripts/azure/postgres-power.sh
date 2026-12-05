#!/usr/bin/env bash
# Starts, stops or shows the PostgreSQL Flexible Server of one CareBridge environment (#97, ADR-017 cost guardrail 3).
# The environment's stop schedule (the postgres-schedule module, Logic Apps that stop the server after demo hours and
# start it before them, parameter postgres-auto-stop) does this on its own; this script is for deploying or demoing
# outside demo hours: a stopped server fails the migration jobs and every request that needs the database.
#
#   scripts/azure/postgres-power.sh <resource-group> start|stop|status [--dry-run]
#
#   start       start every stopped server in the resource group (and wait until it is ready)
#   stop        stop every ready server in the resource group
#   status      print each server's name and state
#   --dry-run   print the start or stop commands instead of running them
#
# A resource group that does not exist (an environment that is torn down, or not deployed yet) is not an error:
# there is nothing to start or stop.
#
# Environment:
#   AZ   the Azure CLI to run (default: az); the tests point it at a fake (scripts/azure/tests)
#
# Requires the Azure CLI, signed in (azure/login with OIDC in CI), with Contributor (or Owner) on the resource group.
#
# Status: a reference for your own subscription. This project does not deploy to Azure, so the script has never run
# against it (out of scope); it is tested against a fake 'az' (scripts/azure/tests/cd-scripts.test.sh). See
# docs/deployment/azure.md, "How it is verified locally".
set -euo pipefail

usage() {
  echo "Usage: $0 <resource-group> start|stop|status [--dry-run]" >&2
  exit 2
}

[ $# -ge 2 ] || usage
resource_group="$1"
action="$2"
shift 2
dry_run=false
for argument in "$@"; do
  case "$argument" in
    --dry-run) dry_run=true ;;
    *) usage ;;
  esac
done
case "$action" in
  start | stop | status) ;;
  *) usage ;;
esac

az_cli="${AZ:-az}"

if [ "$("$az_cli" group exists --name "$resource_group")" != "true" ]; then
  echo "Resource group $resource_group does not exist; no PostgreSQL server to $action."
  exit 0
fi

servers="$("$az_cli" postgres flexible-server list --resource-group "$resource_group" --query "[].[name, state]" --output tsv)"
if [ -z "$servers" ]; then
  echo "No PostgreSQL server in $resource_group."
  exit 0
fi

while IFS=$'\t' read -r server state; do
  [ -n "$server" ] || continue
  case "$action" in
    status)
      echo "$server: $state"
      continue
      ;;
    start) wanted_from=Stopped verb=Starting done_state=started ;;
    stop) wanted_from=Ready verb=Stopping done_state=stopped ;;
  esac
  if [ "$state" != "$wanted_from" ]; then
    echo "$server is $state; nothing to $action."
    continue
  fi
  command=("$az_cli" postgres flexible-server "$action" --resource-group "$resource_group" --name "$server")
  if [ "$dry_run" = true ]; then
    echo "DRY-RUN: ${command[*]}"
    continue
  fi
  echo "$verb PostgreSQL server $server (this takes a few minutes)..."
  "${command[@]}" >/dev/null
  echo "$server: $done_state."
done <<<"$servers"
