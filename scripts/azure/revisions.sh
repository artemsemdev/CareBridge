#!/usr/bin/env bash
# Revisions of the container apps of one environment, for the deploy workflow (#59): what serves traffic before a
# deployment, the switch to the new revisions, the wait until they are healthy, the rollback after a failed smoke test
# and the clean-up after a good one. The apps run in multiple-revision mode (PublishWithRevisionRollback in
# src/AppHost/CareBridge.Hosting), so the previous revision stays active and a rollback is a traffic switch, not a
# redeployment.
#
#   scripts/azure/revisions.sh capture  <resource-group> <file>   record the revisions that serve traffic now
#   scripts/azure/revisions.sh activate <resource-group>          send all traffic of every app with ingress to its latest revision
#   scripts/azure/revisions.sh wait-healthy <resource-group> [--timeout <seconds>]
#                                                                 wait until every app's latest revision is provisioned and healthy
#   scripts/azure/revisions.sh rollback <resource-group> <file>   reactivate the recorded revisions, give them their traffic
#                                                                 back and deactivate the new revisions
#   scripts/azure/revisions.sh retire   <resource-group>          deactivate every revision except each app's latest
#   scripts/azure/revisions.sh url      <resource-group> <app>    print https://<the app's ingress FQDN>
#
# Options for every command: --dry-run prints the commands that would change something ('revision activate',
# 'revision deactivate', 'ingress traffic set') instead of running them; read-only queries still run.
#
# The capture file is tab-separated, one line per revision that receives traffic:
#   <app> <revision> <weight> <ingress: yes|no>
# An app without ingress (no traffic split) is recorded with its latest ready revision and weight 100. An app that does
# not exist yet (the first deployment) has no line: there is nothing to roll back to.
#
# Environment:
#   AZ              the Azure CLI to run (default: az); the tests point it at a fake (scripts/azure/tests)
#   POLL_INTERVAL   seconds between health checks (default 10)
#
# Requires the Azure CLI with the containerapp extension, signed in (azure/login with OIDC in CI), with Contributor (or
# Owner) on the resource group.
#
# Status: a reference for your own subscription. This project does not deploy to Azure, so the script has never run
# against it (out of scope); it is tested against a fake 'az' (scripts/azure/tests/cd-scripts.test.sh). See
# docs/deployment/azure.md, "How it is verified locally".
set -euo pipefail

usage() {
  sed -n '9,16p' "${BASH_SOURCE[0]}" | sed 's/^# \{0,1\}//' >&2
  exit 2
}

az_cli="${AZ:-az}"
poll_interval="${POLL_INTERVAL:-10}"

[ $# -ge 2 ] || usage
command="$1"
resource_group="$2"
shift 2

dry_run=false
timeout_seconds=600
positional=()
while [ $# -gt 0 ]; do
  case "$1" in
    --dry-run)
      dry_run=true
      shift
      ;;
    --timeout)
      [ $# -ge 2 ] || usage
      timeout_seconds="$2"
      shift 2
      ;;
    -*) usage ;;
    *)
      positional+=("$1")
      shift
      ;;
  esac
done
case "$timeout_seconds" in
  '' | *[!0-9]*) usage ;;
esac

# Read-only Azure CLI call.
query() {
  "$az_cli" "$@"
}

# A call that changes the environment; printed instead of run with --dry-run.
change() {
  if [ "$dry_run" = true ]; then
    echo "DRY-RUN: $az_cli $*"
  else
    echo "+ az $*"
    "$az_cli" "$@"
  fi
}

# The tab-separated output of 'az ... --output tsv' prints a null as an empty field (older CLIs print "None").
is_null() {
  [ -z "$1" ] || [ "$1" = "None" ] || [ "$1" = "null" ]
}

list_apps() {
  query containerapp list --resource-group "$resource_group" --query "[].name" --output tsv | LC_ALL=C sort
}

has_ingress() {
  local fqdn
  fqdn="$(query containerapp show --name "$1" --resource-group "$resource_group" \
    --query properties.configuration.ingress.fqdn --output tsv)"
  ! is_null "$fqdn"
}

latest_revision() {
  query containerapp show --name "$1" --resource-group "$resource_group" --query properties.latestRevisionName --output tsv
}

capture() {
  local file="$1" app latest_ready revision weight latest ingress lines
  mkdir -p "$(dirname "$file")"
  : >"$file"
  while IFS= read -r app; do
    [ -n "$app" ] || continue
    latest_ready="$(query containerapp show --name "$app" --resource-group "$resource_group" \
      --query properties.latestReadyRevisionName --output tsv)"
    if is_null "$latest_ready"; then
      echo "warning: $app has no ready revision; nothing to roll back to." >&2
      continue
    fi
    if has_ingress "$app"; then
      ingress=yes
      lines=0
      while IFS=$'\t' read -r revision weight latest; do
        if [ "$latest" = "True" ] || [ "$latest" = "true" ] || is_null "$revision"; then
          revision="$latest_ready"
        fi
        if [ "${weight:-0}" -gt 0 ]; then
          printf '%s\t%s\t%s\t%s\n' "$app" "$revision" "$weight" "$ingress" >>"$file"
          lines=$((lines + 1))
        fi
      done < <(query containerapp ingress traffic show --name "$app" --resource-group "$resource_group" \
        --query "[].[revisionName, to_string(weight), to_string(latestRevision)]" --output tsv)
      if [ "$lines" -eq 0 ]; then
        printf '%s\t%s\t100\t%s\n' "$app" "$latest_ready" "$ingress" >>"$file"
      fi
    else
      printf '%s\t%s\t100\tno\n' "$app" "$latest_ready" >>"$file"
    fi
  done < <(list_apps)
  echo "Recorded the revisions that serve traffic in $resource_group ($file):"
  if [ -s "$file" ]; then
    cat "$file"
  else
    echo "  (none: no container app has a ready revision yet)"
  fi
}

activate() {
  local app
  while IFS= read -r app; do
    [ -n "$app" ] || continue
    if has_ingress "$app"; then
      change containerapp ingress traffic set --name "$app" --resource-group "$resource_group" --revision-weight latest=100
    fi
  done < <(list_apps)
}

wait_healthy() {
  local app revision deadline provisioning health running failed=false
  while IFS= read -r app; do
    [ -n "$app" ] || continue
    revision="$(latest_revision "$app")"
    deadline=$((SECONDS + timeout_seconds))
    while :; do
      IFS=$'\t' read -r provisioning health running < <(query containerapp revision show --name "$app" \
        --resource-group "$resource_group" --revision "$revision" \
        --query "[properties.provisioningState, properties.healthState, properties.runningState]" --output tsv) || true
      if [ "$provisioning" = "Provisioned" ] && [ "$health" = "Healthy" ]; then
        echo "$app: revision $revision is provisioned and healthy (${running:-running state unknown})."
        break
      fi
      if [ "$provisioning" = "Failed" ] || [ "$running" = "Failed" ] || [ "$running" = "Degraded" ]; then
        echo "::error::$app: revision $revision is $provisioning, health ${health:-unknown}, ${running:-unknown}." >&2
        failed=true
        break
      fi
      if [ "$SECONDS" -ge "$deadline" ]; then
        echo "::error::$app: revision $revision was not healthy within $timeout_seconds s" \
          "($provisioning, health ${health:-unknown}, ${running:-unknown})." >&2
        failed=true
        break
      fi
      sleep "$poll_interval"
    done
  done < <(list_apps)
  [ "$failed" = false ]
}

rollback() {
  local file="$1" app revision weight ingress current failed=false
  if [ ! -f "$file" ]; then
    echo "::error::$file does not exist: the revisions were not captured before the deployment." >&2
    return 1
  fi
  local apps
  apps="$(cut -f 1 "$file" | awk '!seen[$0]++')"
  if [ -z "$apps" ]; then
    echo "::warning::No previous revisions were recorded (first deployment): nothing to roll back to."
  fi

  while IFS= read -r app; do
    [ -n "$app" ] || continue
    echo "Rolling back $app..."
    local weights=() previous=() app_ingress=no
    # 'read' clears its variables when it reaches the end of the input, so the ingress flag is kept separately.
    while IFS=$'\t' read -r _ revision weight ingress; do
      previous+=("$revision")
      weights+=("$revision=$weight")
      app_ingress="$ingress"
    done < <(awk -F '\t' -v app="$app" '$1 == app' "$file")

    for revision in "${previous[@]}"; do
      change containerapp revision activate --name "$app" --resource-group "$resource_group" --revision "$revision" ||
        failed=true
    done
    if [ "$app_ingress" = "yes" ]; then
      change containerapp ingress traffic set --name "$app" --resource-group "$resource_group" \
        --revision-weight "${weights[@]}" || failed=true
    fi

    current="$(latest_revision "$app")"
    local is_previous=false
    for revision in "${previous[@]}"; do
      [ "$revision" = "$current" ] && is_previous=true
    done
    if ! is_null "$current" && [ "$is_previous" = false ]; then
      change containerapp revision deactivate --name "$app" --resource-group "$resource_group" --revision "$current" ||
        failed=true
    fi
  done <<<"$apps"

  # Apps that this deployment created have no previous revision.
  while IFS= read -r app; do
    [ -n "$app" ] || continue
    if ! grep -q -x -F "$app" <<<"$apps"; then
      echo "::warning::$app did not exist before this deployment; it has no previous revision and is left as it is."
    fi
  done < <(list_apps)

  if [ "$failed" = true ]; then
    echo "::error::The rollback did not complete; check the revisions in $resource_group by hand." >&2
    return 1
  fi
  echo "Rolled back to the revisions recorded in $file."
}

retire() {
  local app current revision
  while IFS= read -r app; do
    [ -n "$app" ] || continue
    current="$(latest_revision "$app")"
    while IFS= read -r revision; do
      if [ -n "$revision" ] && [ "$revision" != "$current" ]; then
        change containerapp revision deactivate --name "$app" --resource-group "$resource_group" --revision "$revision"
      fi
    done < <(query containerapp revision list --name "$app" --resource-group "$resource_group" \
      --query "[?properties.active].name" --output tsv)
  done < <(list_apps)
}

url() {
  local fqdn
  fqdn="$(query containerapp show --name "$1" --resource-group "$resource_group" \
    --query properties.configuration.ingress.fqdn --output tsv)"
  if is_null "$fqdn"; then
    echo "::error::$1 in $resource_group has no ingress." >&2
    return 1
  fi
  echo "https://$fqdn"
}

case "$command" in
  capture)
    [ ${#positional[@]} -eq 1 ] || usage
    capture "${positional[0]}"
    ;;
  activate)
    [ ${#positional[@]} -eq 0 ] || usage
    activate
    ;;
  wait-healthy)
    [ ${#positional[@]} -eq 0 ] || usage
    wait_healthy
    ;;
  rollback)
    [ ${#positional[@]} -eq 1 ] || usage
    rollback "${positional[0]}"
    ;;
  retire)
    [ ${#positional[@]} -eq 0 ] || usage
    retire
    ;;
  url)
    [ ${#positional[@]} -eq 1 ] || usage
    url "${positional[0]}"
    ;;
  *) usage ;;
esac
