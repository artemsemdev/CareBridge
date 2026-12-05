#!/usr/bin/env bash
# Tests of the deploy workflow's scripts (#59) against a fake Azure CLI (scripts/azure/tests/fake-az), a fake Aspire
# CLI, curl and pnpm: the migration jobs, the revision capture, the switch to the new revisions, the health wait, the
# rollback and the clean-up, the post-deployment smoke script, deploy.sh --migration-jobs and the alert rules deploy.sh
# deploys (#278), teardown.sh (#57), and postgres-power.sh and spin-up.sh (#97). Nothing here talks to Azure. Run by the
# azure-infra job in .github/workflows/ci.yml.
#
#   scripts/azure/tests/cd-scripts.test.sh
set -euo pipefail

repo_root="$(cd "$(dirname "${BASH_SOURCE[0]}")/../../.." && pwd)"
scripts="$repo_root/scripts/azure"
work="$(mktemp -d "${TMPDIR:-/tmp}/carebridge-cd-tests.XXXXXX")"
trap 'rm -rf "$work"' EXIT

export AZ="$scripts/tests/fake-az"
export POLL_INTERVAL=0
export FAKE_AZ_LOG FAKE_AZ_STATE
rg=cb-dev-rg
tab=$'\t'

passed=0
failed=0
tests=0
current=""

# Starts a test with an empty fake Azure.
begin() {
  current="$1"
  tests=$((tests + 1))
  FAKE_AZ_STATE="$work/test-$tests/state"
  FAKE_AZ_LOG="$work/test-$tests/az.log"
  rm -rf "$FAKE_AZ_STATE"
  mkdir -p "$FAKE_AZ_STATE"
  : >"$FAKE_AZ_LOG"
}

# Reports a failed expectation; a test counts as failed once, however many of its expectations fail.
fail() {
  echo "FAIL: ${current:-(same test)}: $*" >&2
  if [ -n "$current" ]; then
    failed=$((failed + 1))
    current=""
  fi
}

end() {
  if [ -n "$current" ]; then
    echo "ok: $current"
    passed=$((passed + 1))
  fi
}

# Runs a command, keeps its output in $output and its exit status in $status.
run() {
  status=0
  output="$("$@" 2>&1)" || status=$?
}

expect_status() {
  [ "$status" -eq "$1" ] || fail "exit status $status, expected $1. Output:"$'\n'"$output"
}

expect_output() {
  grep -q -F -- "$1" <<<"$output" || fail "output lacks '$1'. Output:"$'\n'"$output"
}

expect_call() {
  grep -q -x -F -- "$1" "$FAKE_AZ_LOG" || fail "az was not called with '$1'. Calls:"$'\n'"$(cat "$FAKE_AZ_LOG")"
}

expect_no_call() {
  if grep -q -E -- "$1" "$FAKE_AZ_LOG"; then
    fail "az was called matching '$1'. Calls:"$'\n'"$(cat "$FAKE_AZ_LOG")"
  fi
}

# The line number of a call in the log (0 when missing), to check the order of calls.
line_of() {
  grep -n -x -F -- "$1" "$FAKE_AZ_LOG" | head -n 1 | cut -d : -f 1 || true
}

expect_order() {
  local first second
  first="$(line_of "$1")"
  second="$(line_of "$2")"
  if [ -z "$first" ] || [ -z "$second" ] || [ "$first" -ge "$second" ]; then
    fail "expected '$1' before '$2'. Calls:"$'\n'"$(cat "$FAKE_AZ_LOG")"
  fi
}

# An environment with the BFF: external ingress, revision bff--new deployed, bff--old serving before.
bff_state() {
  echo bff >"$FAKE_AZ_STATE/apps"
  echo bff.example.azurecontainerapps.io >"$FAKE_AZ_STATE/bff.fqdn"
  echo bff--new >"$FAKE_AZ_STATE/bff.latest"
  echo bff--old >"$FAKE_AZ_STATE/bff.latestReady"
  printf '\t100\tTrue\n' >"$FAKE_AZ_STATE/bff.traffic"
}

# --- run-migration-jobs.sh ------------------------------------------------------------------------------------------

# Every migration job that infra/azure publishes, in the order run-migration-jobs.sh starts them.
migration_jobs=()
while IFS= read -r job; do migration_jobs+=("$job"); done < <("$scripts/run-migration-jobs.sh" --list)
[ "${#migration_jobs[@]}" -gt 0 ] || { echo "run-migration-jobs.sh --list printed no jobs" >&2; exit 1; }

# Gives every migration job the same status sequence. A job without one would report an empty status forever.
set_job_statuses() {
  local job
  for job in "${migration_jobs[@]}"; do
    printf '%b' "$1" >"$FAKE_AZ_STATE/$job.status"
  done
}

begin "run-migration-jobs --list names the migrators that infra/azure publishes as jobs, never the demo reset"
run "$scripts/run-migration-jobs.sh" --list
expect_status 0
expect_output "bff-migrator"
[ "$(grep -c . <<<"$output")" -eq "$(grep -l "'Microsoft.App/jobs@" "$repo_root"/infra/azure/*-migrator/*.bicep | wc -l | tr -d ' ')" ] ||
  fail "--list printed a different number of jobs than infra/azure has migrators: $output"
grep -q "'Microsoft.App/jobs@" "$repo_root"/infra/azure/demo-reset/demo-reset.bicep ||
  fail "infra/azure/demo-reset is not a Container Apps job (#99)."
if grep -q -x -F "demo-reset" <<<"$output"; then
  fail "--list printed the demo-reset job, which only an operator starts (#99): $output"
fi
end

begin "run-migration-jobs starts each job and waits until it succeeds"
set_job_statuses 'Running\nRunning\nSucceeded\n'
run "$scripts/run-migration-jobs.sh" "$rg"
expect_status 0
for job in "${migration_jobs[@]}"; do
  expect_call "containerapp job start --name $job --resource-group $rg --query name --output tsv"
  expect_call "containerapp job execution show --name $job --resource-group $rg --job-execution-name $job-execution-1 --query properties.status --output tsv"
  [ "$(grep -c "job execution show --name $job " "$FAKE_AZ_LOG")" -eq 3 ] || fail "expected three status checks of $job"
  expect_output "Migration job $job succeeded"
done
end

begin "run-migration-jobs fails when a job fails"
set_job_statuses 'Running\nFailed\n'
run "$scripts/run-migration-jobs.sh" "$rg"
expect_status 1
expect_output "ended with status Failed"
end

begin "run-migration-jobs fails when a job does not finish in time"
set_job_statuses 'Running\n'
run "$scripts/run-migration-jobs.sh" "$rg" --timeout 0
expect_status 1
expect_output "did not finish within 0 s"
end

begin "run-migration-jobs --dry-run starts nothing"
run "$scripts/run-migration-jobs.sh" "$rg" --dry-run
expect_status 0
for job in "${migration_jobs[@]}"; do
  expect_output "DRY-RUN: $AZ containerapp job start --name $job --resource-group $rg"
done
expect_no_call "job start"
end

# --- revisions.sh capture -------------------------------------------------------------------------------------------

begin "capture records the latest ready revision behind 'latest' traffic"
bff_state
run "$scripts/revisions.sh" capture "$rg" "$work/previous.tsv"
expect_status 0
[ "$(cat "$work/previous.tsv")" = "bff${tab}bff--old${tab}100${tab}yes" ] || fail "capture wrote: $(cat "$work/previous.tsv")"
end

begin "capture records a traffic split by revision name, without revisions at 0 %"
bff_state
printf 'bff--a\t80\tFalse\nbff--b\t20\tFalse\nbff--c\t0\tFalse\n' >"$FAKE_AZ_STATE/bff.traffic"
run "$scripts/revisions.sh" capture "$rg" "$work/split.tsv"
expect_status 0
[ "$(cat "$work/split.tsv")" = "bff${tab}bff--a${tab}80${tab}yes"$'\n'"bff${tab}bff--b${tab}20${tab}yes" ] ||
  fail "capture wrote: $(cat "$work/split.tsv")"
end

begin "capture records an app without ingress with its latest ready revision"
echo worker >"$FAKE_AZ_STATE/apps"
echo worker--1 >"$FAKE_AZ_STATE/worker.latestReady"
run "$scripts/revisions.sh" capture "$rg" "$work/worker.tsv"
expect_status 0
[ "$(cat "$work/worker.tsv")" = "worker${tab}worker--1${tab}100${tab}no" ] || fail "capture wrote: $(cat "$work/worker.tsv")"
expect_no_call "ingress traffic show"
end

begin "capture writes an empty file before the first deployment"
: >"$FAKE_AZ_STATE/apps"
run "$scripts/revisions.sh" capture "$rg" "$work/empty.tsv"
expect_status 0
[ ! -s "$work/empty.tsv" ] || fail "expected an empty file"
end

# --- revisions.sh activate, wait-healthy, retire, url ---------------------------------------------------------------

begin "activate sends all traffic of every app with ingress to its latest revision"
bff_state
printf 'bff\nworker\n' >"$FAKE_AZ_STATE/apps"
run "$scripts/revisions.sh" activate "$rg"
expect_status 0
expect_call "containerapp ingress traffic set --name bff --resource-group $rg --revision-weight latest=100"
expect_no_call "traffic set --name worker"
end

begin "wait-healthy passes when every latest revision is provisioned and healthy"
bff_state
printf 'Provisioned\tHealthy\tRunning\n' >"$FAKE_AZ_STATE/bff.health"
run "$scripts/revisions.sh" wait-healthy "$rg"
expect_status 0
expect_call "containerapp revision show --name bff --resource-group $rg --revision bff--new --query [properties.provisioningState, properties.healthState, properties.runningState] --output tsv"
end

begin "wait-healthy fails on a failed revision"
bff_state
printf 'Failed\tUnhealthy\tFailed\n' >"$FAKE_AZ_STATE/bff.health"
run "$scripts/revisions.sh" wait-healthy "$rg"
expect_status 1
expect_output "bff: revision bff--new is Failed"
end

begin "wait-healthy fails when a revision stays unhealthy past the timeout"
bff_state
printf 'Provisioned\tUnhealthy\tActivating\n' >"$FAKE_AZ_STATE/bff.health"
run "$scripts/revisions.sh" wait-healthy "$rg" --timeout 0
expect_status 1
expect_output "was not healthy within 0 s"
end

begin "retire deactivates every active revision except the latest"
bff_state
printf 'bff--old\nbff--new\n' >"$FAKE_AZ_STATE/bff.active"
run "$scripts/revisions.sh" retire "$rg"
expect_status 0
expect_call "containerapp revision deactivate --name bff --resource-group $rg --revision bff--old"
expect_no_call "deactivate .*--revision bff--new"
end

begin "url prints the app's https address"
bff_state
run "$scripts/revisions.sh" url "$rg" bff
expect_status 0
[ "$output" = "https://bff.example.azurecontainerapps.io" ] || fail "url printed: $output"
end

# --- revisions.sh rollback ------------------------------------------------------------------------------------------

begin "rollback reactivates the previous revision, gives it the traffic back, then deactivates the new one"
bff_state
printf 'bff\tbff--old\t100\tyes\n' >"$work/rollback.tsv"
run "$scripts/revisions.sh" rollback "$rg" "$work/rollback.tsv"
expect_status 0
activate_call="containerapp revision activate --name bff --resource-group $rg --revision bff--old"
traffic_call="containerapp ingress traffic set --name bff --resource-group $rg --revision-weight bff--old=100"
deactivate_call="containerapp revision deactivate --name bff --resource-group $rg --revision bff--new"
expect_call "$activate_call"
expect_call "$traffic_call"
expect_call "$deactivate_call"
expect_order "$activate_call" "$traffic_call"
expect_order "$traffic_call" "$deactivate_call"
end

begin "rollback restores a traffic split"
bff_state
printf 'bff\tbff--a\t80\tyes\nbff\tbff--b\t20\tyes\n' >"$work/rollback-split.tsv"
run "$scripts/revisions.sh" rollback "$rg" "$work/rollback-split.tsv"
expect_status 0
expect_call "containerapp revision activate --name bff --resource-group $rg --revision bff--a"
expect_call "containerapp revision activate --name bff --resource-group $rg --revision bff--b"
expect_call "containerapp ingress traffic set --name bff --resource-group $rg --revision-weight bff--a=80 bff--b=20"
expect_call "containerapp revision deactivate --name bff --resource-group $rg --revision bff--new"
end

begin "rollback does not deactivate a revision that was already serving"
bff_state
echo bff--old >"$FAKE_AZ_STATE/bff.latest"
printf 'bff\tbff--old\t100\tyes\n' >"$work/unchanged.tsv"
run "$scripts/revisions.sh" rollback "$rg" "$work/unchanged.tsv"
expect_status 0
expect_no_call "revision deactivate"
end

begin "rollback of an app without ingress reactivates its revision without a traffic call"
echo worker >"$FAKE_AZ_STATE/apps"
echo worker--2 >"$FAKE_AZ_STATE/worker.latest"
printf 'worker\tworker--1\t100\tno\n' >"$work/worker-rollback.tsv"
run "$scripts/revisions.sh" rollback "$rg" "$work/worker-rollback.tsv"
expect_status 0
expect_call "containerapp revision activate --name worker --resource-group $rg --revision worker--1"
expect_call "containerapp revision deactivate --name worker --resource-group $rg --revision worker--2"
expect_no_call "traffic set"
end

begin "rollback warns about apps this deployment created and leaves them"
bff_state
printf 'bff\nreporting\n' >"$FAKE_AZ_STATE/apps"
printf 'bff\tbff--old\t100\tyes\n' >"$work/new-app.tsv"
run "$scripts/revisions.sh" rollback "$rg" "$work/new-app.tsv"
expect_status 0
expect_output "reporting did not exist before this deployment"
expect_no_call "--name reporting --resource-group $rg --revision"
end

begin "rollback --dry-run changes nothing"
bff_state
printf 'bff\tbff--old\t100\tyes\n' >"$work/dry.tsv"
run "$scripts/revisions.sh" rollback "$rg" "$work/dry.tsv" --dry-run
expect_status 0
expect_output "DRY-RUN: $AZ containerapp ingress traffic set --name bff --resource-group $rg --revision-weight bff--old=100"
expect_no_call "revision activate|revision deactivate|traffic set"
end

begin "rollback fails without a capture file"
bff_state
run "$scripts/revisions.sh" rollback "$rg" "$work/missing.tsv"
expect_status 1
expect_output "were not captured"
end

# --- post-deploy-smoke.sh -------------------------------------------------------------------------------------------

fakes="$work/bin"
mkdir -p "$fakes"
cat >"$fakes/curl" <<'EOF'
#!/usr/bin/env bash
echo "curl $*" >>"$FAKE_AZ_LOG"
printf '%s' "${FAKE_HTTP_STATUS:-200}"
EOF
# Reports which E2E variables are set, never their values.
cat >"$fakes/pnpm" <<'EOF'
#!/usr/bin/env bash
echo "pnpm $* in $(basename "$PWD")"
echo "base=$E2E_BASE_URL provider=$E2E_IDENTITY_PROVIDER"
for name in E2E_PASSWORD_CORA E2E_PASSWORD_DR_LEE E2E_PASSWORD_OMAR E2E_PASSWORD_AVA; do
  if [ -n "${!name:-}" ]; then echo "$name=set"; fi
done
exit "${FAKE_PNPM_STATUS:-0}"
EOF
chmod +x "$fakes/curl" "$fakes/pnpm"
export CURL="$fakes/curl" PNPM="$fakes/pnpm"

begin "post-deploy-smoke probes the BFF, reads the persona passwords from Key Vault and runs @smoke against Entra"
echo cb-dev-kv-abc123 >"$FAKE_AZ_STATE/vault"
run env GITHUB_ACTIONS=true "$scripts/post-deploy-smoke.sh" "$rg" https://bff.example.azurecontainerapps.io
expect_status 0
grep -q "curl .*https://bff.example.azurecontainerapps.io/health/live" "$FAKE_AZ_LOG" || fail "no liveness probe"
grep -q "curl .*https://bff.example.azurecontainerapps.io/health/ready" "$FAKE_AZ_LOG" || fail "no readiness probe"
expect_call "keyvault secret show --vault-name cb-dev-kv-abc123 --name persona-dr-lee-password --query value --output tsv"
expect_output "pnpm test:smoke in e2e"
expect_output "base=https://bff.example.azurecontainerapps.io provider=entra"
for persona in CORA DR_LEE OMAR AVA; do
  expect_output "E2E_PASSWORD_$persona=set"
done
expect_output "::add-mask::synthetic-password-persona-cora-password"
end

begin "post-deploy-smoke fails when the smoke tests fail"
echo cb-dev-kv-abc123 >"$FAKE_AZ_STATE/vault"
run env FAKE_PNPM_STATUS=1 "$scripts/post-deploy-smoke.sh" "$rg" https://bff.example.azurecontainerapps.io
expect_status 1
end

begin "post-deploy-smoke fails when a health probe does not answer 200"
run env FAKE_HTTP_STATUS=503 PROBE_TIMEOUT=0 "$scripts/post-deploy-smoke.sh" "$rg" https://bff.example.azurecontainerapps.io
expect_status 1
expect_output "answered 503"
expect_no_call "keyvault"
end

begin "post-deploy-smoke rejects a URL that is not https"
run "$scripts/post-deploy-smoke.sh" "$rg" http://bff.example.azurecontainerapps.io
expect_status 2
end

# --- deploy.sh --migration-jobs -------------------------------------------------------------------------------------

cat >"$fakes/aspire" <<'EOF'
#!/usr/bin/env bash
echo "aspire $*" >>"$FAKE_AZ_LOG"
EOF
chmod +x "$fakes/aspire"

deploy_env=(
  AZURE_SUBSCRIPTION_ID=00000000-0000-0000-0000-000000000000
  CAREBRIDGE_BFF_OIDC_AUTHORITY=https://example.ciamlogin.com/00000000-0000-0000-0000-000000000000/v2.0
  CAREBRIDGE_BFF_OIDC_CLIENT_ID=00000000-0000-0000-0000-000000000001
  CAREBRIDGE_ENTRA_TENANT_ID=00000000-0000-0000-0000-000000000000
  CAREBRIDGE_CARE_MANAGEMENT_API_CLIENT_ID=00000000-0000-0000-0000-000000000003
  CAREBRIDGE_MONITORING_API_CLIENT_ID=00000000-0000-0000-0000-000000000004
  CAREBRIDGE_COORDINATION_API_CLIENT_ID=00000000-0000-0000-0000-000000000005
  CAREBRIDGE_NOTIFICATIONS_API_CLIENT_ID=00000000-0000-0000-0000-000000000006
  CAREBRIDGE_AUDIT_API_CLIENT_ID=00000000-0000-0000-0000-000000000007
  CAREBRIDGE_INSIGHTS_API_CLIENT_ID=00000000-0000-0000-0000-000000000008
  CAREBRIDGE_SYNTHETIC_DATA_CLIENT_ID=00000000-0000-0000-0000-000000000009
  CAREBRIDGE_POSTGRES_ADMIN_GROUP_OBJECT_ID=00000000-0000-0000-0000-000000000002
  CAREBRIDGE_POSTGRES_ADMIN_GROUP_NAME=carebridge-operators
)

begin "deploy.sh --migration-jobs deploys each migration job with its Aspire step, and nothing else"
run env PATH="$fakes:$PATH" "${deploy_env[@]}" "$scripts/deploy.sh" dev --migration-jobs
expect_status 0
expect_call "aspire do deploy-bff-migrator --apphost src/AppHost/CareBridge.AppHost/CareBridge.AppHost.csproj --environment dev --non-interactive"
expect_no_call "^aspire deploy"
end

begin "deploy.sh deploys the whole environment"
run env PATH="$fakes:$PATH" "${deploy_env[@]}" "$scripts/deploy.sh" dev
expect_status 0
expect_call "aspire deploy --apphost src/AppHost/CareBridge.AppHost/CareBridge.AppHost.csproj --environment dev --non-interactive"
end

# 'aspire deploy' applies infra/azure/main.bicep, so the alert rules it deploys are the ones wired there.
begin "deploy.sh deploys the Service Bus dead-letter alert with the SLO alerts, routed to the action group (#278)"
main_bicep="$repo_root/infra/azure/main.bicep"
slo_bicep="$repo_root/infra/azure/slo-alerts/slo-alerts.bicep"
# The slo_alerts module block of main.bicep: from its declaration to the next module.
slo_module="$(sed -n "/^module slo_alerts 'slo-alerts\/slo-alerts.bicep'/,/^}/p" "$main_bicep")"
for wiring in "serviceBusNamespaceId: messaging.outputs.id" "actionGroupId: alert_routing.outputs.id"; do
  grep -q -F -- "$wiring" <<<"$slo_module" || fail "main.bicep's slo_alerts module lacks '$wiring'."
done
dead_letter_alert="$(sed -n "/^resource deadLetterAlert 'Microsoft.Insights\/metricAlerts@/,/^}/p" "$slo_bicep")"
[ -n "$dead_letter_alert" ] || fail "slo-alerts.bicep has no deadLetterAlert metric alert."
for property in "metricNamespace: 'Microsoft.ServiceBus/namespaces'" "metricName: 'DeadletteredMessages'" \
  "name: 'EntityName'" "timeAggregation: 'Maximum'" "operator: 'GreaterThan'" "threshold: 0" "severity: 3" \
  "evaluationFrequency: 'PT15M'" "windowSize: 'PT15M'" "serviceBusNamespaceId" "actionGroupId: actionGroupId" \
  "docs/runbooks/dead-letter-replay.md"; do
  grep -q -F -- "$property" <<<"$dead_letter_alert" || fail "the dead-letter alert lacks '$property'."
done
[ -f "$repo_root/docs/runbooks/dead-letter-replay.md" ] || fail "the alert's runbook docs/runbooks/dead-letter-replay.md is missing."
end

begin "deploy.sh deploys the alert on the contexts' wolverine_dead_letters tables, routed to the action group (#278)"
grep -q -F -- "workspaceId: logs.outputs.logAnalyticsWorkspaceId" <<<"$slo_module" ||
  fail "main.bicep's slo_alerts module does not pass the Log Analytics workspace."
wolverine_alert="$(sed -n "/^resource wolverineDeadLetterAlert 'Microsoft.Insights\/scheduledQueryRules@2023-12-01'/,/^}/p" "$slo_bicep")"
[ -n "$wolverine_alert" ] || fail "slo-alerts.bicep has no wolverineDeadLetterAlert log alert."
for property in "name: '\${namePrefix}-wolverine-dead-letters'" "kind: 'LogAlert'" "severity: 3" "workspaceId" \
  "evaluationFrequency: 'PT15M'" "windowSize: 'PT15M'" "query: trim(wolverineDeadLettersQuery)" \
  "timeAggregation: 'Count'" "operator: 'GreaterThan'" "threshold: 0" "autoMitigate: true" "actionGroupId" \
  "docs/runbooks/dead-letter-replay.md"; do
  grep -q -F -- "$property" <<<"$wolverine_alert" || fail "the Wolverine dead-letter alert lacks '$property'."
done
# The query: the dead-letter gauge of the Wolverine store, latest value per context, above 0.
wolverine_query="$(sed -n "/^var wolverineDeadLettersQuery = '''/,/^'''/p" "$slo_bicep")"
for clause in 'AppMetrics' '| where Name == "carebridge.messaging.dead_letters"' \
  '| where tostring(Properties["carebridge.dead_letter.store"]) == "wolverine"' \
  '| summarize arg_max(TimeGenerated, Sum) by AppRoleName' '| where Sum > 0'; do
  grep -q -F -- "$clause" <<<"$wolverine_query" || fail "the Wolverine dead-letter query lacks '$clause'."
done
end

begin "deploy.sh refuses a full deployment without a context API's or the demo reset's client ID (#203, #99)"
for variable in CAREBRIDGE_CARE_MANAGEMENT_API_CLIENT_ID CAREBRIDGE_MONITORING_API_CLIENT_ID CAREBRIDGE_COORDINATION_API_CLIENT_ID CAREBRIDGE_NOTIFICATIONS_API_CLIENT_ID CAREBRIDGE_AUDIT_API_CLIENT_ID CAREBRIDGE_INSIGHTS_API_CLIENT_ID CAREBRIDGE_SYNTHETIC_DATA_CLIENT_ID; do
  run env PATH="$fakes:$PATH" "${deploy_env[@]}" "$variable=" "$scripts/deploy.sh" dev
  expect_status 2
  expect_no_call "^aspire deploy"
done
end

begin "deploy.sh passes each context API's client ID as its Aspire parameter, without printing the value"
run env PATH="$fakes:$PATH" "${deploy_env[@]}" "$scripts/deploy.sh" dev --dry-run
expect_status 0
expect_output "Parameters__care-management-api-client-id=..."
expect_output "Parameters__monitoring-api-client-id=..."
expect_output "Parameters__coordination-api-client-id=..."
expect_output "Parameters__notifications-api-client-id=..."
expect_output "Parameters__audit-api-client-id=..."
expect_output "Parameters__insights-api-client-id=..."
expect_output "Parameters__synthetic-data-client-id=..."
for value in 00000000-0000-0000-0000-000000000003 00000000-0000-0000-0000-000000000004 00000000-0000-0000-0000-000000000005 00000000-0000-0000-0000-000000000006 00000000-0000-0000-0000-000000000007 00000000-0000-0000-0000-000000000009; do
  if grep -q -F -- "$value" <<<"$output"; then
    fail "the dry run printed a client ID's value. Output:"$'\n'"$output"
  fi
done
end

begin "deploy.sh passes the optional alert e-mail as the alert-email parameter (#96), without printing it"
run env PATH="$fakes:$PATH" "${deploy_env[@]}" CAREBRIDGE_ALERT_EMAIL=oncall@example.com "$scripts/deploy.sh" dev --dry-run
expect_status 0
expect_output "Parameters__alert-email=..."
if grep -q -F -- "oncall@example.com" <<<"$output"; then
  fail "the dry run printed the alert e-mail. Output:"$'\n'"$output"
fi
end

begin "deploy.sh deploys without an alert e-mail: the parameter keeps the AppHost's default (no receiver)"
run env PATH="$fakes:$PATH" "${deploy_env[@]}" "$scripts/deploy.sh" dev --dry-run
expect_status 0
if grep -q -F -- "Parameters__alert-email" <<<"$output"; then
  fail "alert-email was passed although CAREBRIDGE_ALERT_EMAIL is unset. Output:"$'\n'"$output"
fi
end

begin "deploy.sh passes CAREBRIDGE_POSTGRES_AUTO_STOP as the postgres-auto-stop parameter (#97)"
for value in true false; do
  run env PATH="$fakes:$PATH" "${deploy_env[@]}" CAREBRIDGE_POSTGRES_AUTO_STOP="$value" "$scripts/deploy.sh" dev --dry-run
  expect_status 0
  expect_output "Parameters__postgres-auto-stop=..."
done
run env PATH="$fakes:$PATH" "${deploy_env[@]}" "$scripts/deploy.sh" dev --dry-run
if grep -q -F -- "Parameters__postgres-auto-stop" <<<"$output"; then
  fail "postgres-auto-stop was passed although CAREBRIDGE_POSTGRES_AUTO_STOP is unset. Output:"$'\n'"$output"
fi
end

begin "deploy.sh rejects a CAREBRIDGE_POSTGRES_AUTO_STOP that is not true or false"
run env PATH="$fakes:$PATH" "${deploy_env[@]}" CAREBRIDGE_POSTGRES_AUTO_STOP=yes "$scripts/deploy.sh" dev
expect_status 2
expect_output "CAREBRIDGE_POSTGRES_AUTO_STOP"
expect_no_call "^aspire"
end

begin "deploy.sh refuses CAREBRIDGE_BUDGET_ALERT_EMAIL, which CAREBRIDGE_ALERT_EMAIL replaces (#97)"
run env PATH="$fakes:$PATH" "${deploy_env[@]}" CAREBRIDGE_BUDGET_ALERT_EMAIL=alerts@example.com "$scripts/deploy.sh" dev
expect_status 2
expect_output "CAREBRIDGE_ALERT_EMAIL"
expect_no_call "^aspire"
end

begin "deploy.sh refuses --key-vault-only together with --migration-jobs"
run env PATH="$fakes:$PATH" "${deploy_env[@]}" "$scripts/deploy.sh" dev --key-vault-only --migration-jobs
expect_status 2
end

# --- teardown.sh ----------------------------------------------------------------------------------------------------

# teardown.sh calls 'az' from PATH, so the fake gets that name in a directory of its own.
az_bin="$work/az-bin"
mkdir -p "$az_bin"
ln -s "$AZ" "$az_bin/az"
subscription=00000000-0000-0000-0000-000000000000
sub="--subscription $subscription"
vault_query="[?tags.app=='carebridge' && tags.env=='dev'].name"
deleted_vault_query="[?properties.tags.app=='carebridge' && properties.tags.env=='dev'].[name, properties.location]"

# An environment with everything teardown.sh deletes: the budget, a workspace, the resource group and its Key Vault.
teardown_state() {
  echo "CareBridge Test" >"$FAKE_AZ_STATE/subscription"
  echo true >"$FAKE_AZ_STATE/group-exists"
  printf 'Name        Type\ncb-dev-cae  Microsoft.App/managedEnvironments\n' >"$FAKE_AZ_STATE/resources"
  : >"$FAKE_AZ_STATE/budget"
  echo cb-dev-log >"$FAKE_AZ_STATE/workspaces"
  echo cb-dev-kv-abc123 >"$FAKE_AZ_STATE/vault"
  printf 'cb-dev-kv-abc123\tswedencentral\n' >"$FAKE_AZ_STATE/deleted-vaults"
}

teardown() {
  run env PATH="$az_bin:$PATH" AZURE_SUBSCRIPTION_ID="$subscription" "$scripts/teardown.sh" "$@"
}

begin "teardown --dry-run lists the resources and the soft-deleted vaults and deletes nothing"
teardown_state
teardown dev --dry-run
expect_status 0
expect_output "Resource group:  cb-dev-rg"
expect_output "cb-dev-cae"
expect_output "Dry run: nothing was deleted."
expect_call "resource list --resource-group cb-dev-rg --query [].{name:name, type:type} --output table $sub"
expect_call "keyvault list-deleted --resource-type vault --query $deleted_vault_query --output tsv $sub"
expect_no_call " delete | purge "
end

begin "teardown refuses to delete without --yes when there is no terminal to confirm on"
teardown_state
teardown dev </dev/null
expect_status 2
expect_output "Refusing to delete without confirmation"
expect_no_call " delete | purge "
end

begin "teardown --yes deletes the budget, the workspace (permanently) and the resource group, then purges the vault"
teardown_state
teardown dev --yes
expect_status 0
budget_call="consumption budget delete --budget-name cb-dev-budget --resource-group cb-dev-rg $sub"
workspace_call="monitor log-analytics workspace delete --resource-group cb-dev-rg --workspace-name cb-dev-log --force true --yes $sub"
group_call="group delete --name cb-dev-rg --yes $sub"
purge_call="keyvault purge --name cb-dev-kv-abc123 --location swedencentral $sub"
expect_call "consumption budget show --budget-name cb-dev-budget --resource-group cb-dev-rg $sub"
expect_call "$budget_call"
expect_call "$workspace_call"
expect_call "keyvault list --resource-group cb-dev-rg --query $vault_query --output tsv $sub"
expect_call "$group_call"
expect_call "$purge_call"
expect_order "$budget_call" "$workspace_call"
expect_order "$workspace_call" "$group_call"
expect_order "$group_call" "$purge_call"
[ "$(grep -c -E ' delete | purge ' "$FAKE_AZ_LOG")" -eq 4 ] || fail "expected exactly four deletions. Calls:"$'\n'"$(cat "$FAKE_AZ_LOG")"
if grep -v -q -F -- " $sub" "$FAKE_AZ_LOG"; then
  fail "a call did not name the subscription. Calls:"$'\n'"$(cat "$FAKE_AZ_LOG")"
fi
expect_output "Environment dev is torn down."
end

begin "teardown --yes skips the budget when there is none"
teardown_state
rm "$FAKE_AZ_STATE/budget"
teardown dev --yes
expect_status 0
expect_no_call "consumption budget delete"
expect_call "group delete --name cb-dev-rg --yes $sub"
end

begin "teardown --yes without the resource group only purges the vaults that an earlier teardown left soft-deleted"
teardown_state
echo false >"$FAKE_AZ_STATE/group-exists"
teardown dev --yes
expect_status 0
expect_output "Resource group cb-dev-rg does not exist"
expect_no_call "resource list|consumption budget|log-analytics|group delete"
expect_call "keyvault purge --name cb-dev-kv-abc123 --location swedencentral $sub"
end

begin "teardown deletes the resource group named in AZURE_RESOURCE_GROUP"
teardown_state
run env PATH="$az_bin:$PATH" AZURE_RESOURCE_GROUP=my-carebridge-rg "$scripts/teardown.sh" dev --yes
expect_status 0
expect_call "group delete --name my-carebridge-rg --yes"
end

begin "teardown stops before deleting anything when az is not signed in"
teardown_state
rm "$FAKE_AZ_STATE/subscription"
teardown dev --yes
expect_status 2
expect_output "Not signed in to Azure"
expect_no_call " delete | purge "
end

begin "teardown rejects an invalid environment name without calling az"
teardown Prod --yes
expect_status 2
[ ! -s "$FAKE_AZ_LOG" ] || fail "az was called: $(cat "$FAKE_AZ_LOG")"
teardown dev --force
expect_status 2
end

begin "teardown --confirm with the resource group's name deletes like --yes"
teardown_state
teardown dev --confirm cb-dev-rg
expect_status 0
expect_call "group delete --name cb-dev-rg --yes $sub"
expect_call "keyvault purge --name cb-dev-kv-abc123 --location swedencentral $sub"
[ "$(grep -c -E ' delete | purge ' "$FAKE_AZ_LOG")" -eq 4 ] || fail "expected exactly four deletions. Calls:"$'\n'"$(cat "$FAKE_AZ_LOG")"
end

begin "teardown --confirm with another name stops before calling Azure at all"
teardown_state
for wrong in cb-demo-rg dev cb-dev-rg- ""; do
  teardown dev --confirm "$wrong"
  expect_status 2
  expect_output "nothing was deleted"
done
[ ! -s "$FAKE_AZ_LOG" ] || fail "az was called: $(cat "$FAKE_AZ_LOG")"
end

begin "teardown --confirm checks the name against AZURE_RESOURCE_GROUP when it is set"
teardown_state
run env PATH="$az_bin:$PATH" AZURE_RESOURCE_GROUP=my-carebridge-rg "$scripts/teardown.sh" dev --confirm cb-dev-rg
expect_status 2
[ ! -s "$FAKE_AZ_LOG" ] || fail "az was called: $(cat "$FAKE_AZ_LOG")"
run env PATH="$az_bin:$PATH" AZURE_RESOURCE_GROUP=my-carebridge-rg "$scripts/teardown.sh" dev --confirm my-carebridge-rg
expect_status 0
expect_call "group delete --name my-carebridge-rg --yes"
end

begin "teardown --confirm --dry-run deletes nothing"
teardown_state
teardown dev --confirm cb-dev-rg --dry-run
expect_status 0
expect_output "Dry run: nothing was deleted."
expect_no_call " delete | purge "
end

begin "teardown rejects --confirm without a name, and --confirm together with --yes"
teardown_state
teardown dev --confirm
expect_status 2
teardown dev --confirm cb-dev-rg --yes
expect_status 2
[ ! -s "$FAKE_AZ_LOG" ] || fail "az was called: $(cat "$FAKE_AZ_LOG")"
end

# --- postgres-power.sh (#97) ----------------------------------------------------------------------------------------

begin "postgres-power start starts a stopped server and leaves a ready one alone"
echo true >"$FAKE_AZ_STATE/group-exists"
printf 'cb-dev-psql-abc123\tStopped\ncb-dev-psql-def456\tReady\n' >"$FAKE_AZ_STATE/postgres-servers"
run "$scripts/postgres-power.sh" "$rg" start
expect_status 0
expect_call "postgres flexible-server list --resource-group $rg --query [].[name, state] --output tsv"
expect_call "postgres flexible-server start --resource-group $rg --name cb-dev-psql-abc123"
expect_no_call "start --resource-group $rg --name cb-dev-psql-def456"
expect_output "cb-dev-psql-def456 is Ready; nothing to start."
end

begin "postgres-power stop stops a ready server; status changes nothing"
echo true >"$FAKE_AZ_STATE/group-exists"
printf 'cb-dev-psql-abc123\tReady\n' >"$FAKE_AZ_STATE/postgres-servers"
run "$scripts/postgres-power.sh" "$rg" stop
expect_status 0
expect_call "postgres flexible-server stop --resource-group $rg --name cb-dev-psql-abc123"
: >"$FAKE_AZ_LOG"
run "$scripts/postgres-power.sh" "$rg" status
expect_status 0
expect_output "cb-dev-psql-abc123: Ready"
expect_no_call "flexible-server (start|stop)"
end

begin "postgres-power --dry-run prints the command and starts nothing"
echo true >"$FAKE_AZ_STATE/group-exists"
printf 'cb-dev-psql-abc123\tStopped\n' >"$FAKE_AZ_STATE/postgres-servers"
run "$scripts/postgres-power.sh" "$rg" start --dry-run
expect_status 0
expect_output "DRY-RUN: $AZ postgres flexible-server start --resource-group $rg --name cb-dev-psql-abc123"
expect_no_call "flexible-server start"
end

begin "postgres-power does nothing when the resource group does not exist"
run "$scripts/postgres-power.sh" "$rg" start
expect_status 0
expect_output "does not exist"
expect_no_call "postgres"
end

begin "postgres-power rejects an unknown action"
run "$scripts/postgres-power.sh" "$rg" restart
expect_status 2
[ ! -s "$FAKE_AZ_LOG" ] || fail "az was called: $(cat "$FAKE_AZ_LOG")"
end

# --- spin-up.sh (#97) -----------------------------------------------------------------------------------------------

# An environment whose PostgreSQL server the schedule has stopped, with its vault, the BFF and the migration jobs.
spin_up_state() {
  echo true >"$FAKE_AZ_STATE/group-exists"
  printf 'cb-dev-psql-abc123\tStopped\n' >"$FAKE_AZ_STATE/postgres-servers"
  echo cb-dev-kv-abc123 >"$FAKE_AZ_STATE/vault"
  bff_state
  printf 'Provisioned\tHealthy\tRunning\n' >"$FAKE_AZ_STATE/bff.health"
  set_job_statuses 'Succeeded\n'
}

spin_up() {
  run env PATH="$fakes:$PATH" "${deploy_env[@]}" "$scripts/spin-up.sh" "$@"
}

aspire_args="--apphost src/AppHost/CareBridge.AppHost/CareBridge.AppHost.csproj --environment dev --non-interactive"

begin "spin-up starts PostgreSQL, checks the client secret, migrates, deploys, switches the traffic and probes the BFF"
spin_up_state
spin_up dev
expect_status 0
pg_call="postgres flexible-server start --resource-group $rg --name cb-dev-psql-abc123"
vault_call="aspire do provision-keyvault $aspire_args"
secret_call="keyvault secret show --vault-name cb-dev-kv-abc123 --name bff-oidc-client-secret --query id --output tsv"
jobs_call="aspire do deploy-bff-migrator $aspire_args"
run_call="containerapp job start --name bff-migrator --resource-group $rg --query name --output tsv"
deploy_call="aspire deploy $aspire_args"
traffic_call="containerapp ingress traffic set --name bff --resource-group $rg --revision-weight latest=100"
for call in "$pg_call" "$vault_call" "$secret_call" "$jobs_call" "$run_call" "$deploy_call" "$traffic_call"; do
  expect_call "$call"
done
expect_order "$pg_call" "$vault_call"
expect_order "$vault_call" "$secret_call"
expect_order "$secret_call" "$jobs_call"
expect_order "$jobs_call" "$run_call"
expect_order "$run_call" "$deploy_call"
expect_order "$deploy_call" "$traffic_call"
grep -q "curl .*https://bff.example.azurecontainerapps.io/health/ready" "$FAKE_AZ_LOG" || fail "no readiness probe"
expect_no_call "persona-.*-password"
expect_output "Environment dev is up: https://bff.example.azurecontainerapps.io"
if grep -q -F -- "synthetic-password" <<<"$output"; then
  fail "spin-up printed a secret's value. Output:"$'\n'"$output"
fi
end

begin "spin-up stops with exit 3 and the setup-entra command when the vault has no client secret, before any deployment"
spin_up_state
echo bff-oidc-client-secret >"$FAKE_AZ_STATE/missing-secrets"
spin_up dev
expect_status 3
expect_output "has no secret 'bff-oidc-client-secret'"
expect_output "setup-entra.ps1"
expect_call "aspire do provision-keyvault $aspire_args"
expect_no_call "deploy-bff-migrator|^aspire deploy|job start|traffic set"
end

begin "spin-up --smoke runs the @smoke tests against the BFF"
spin_up_state
spin_up dev --smoke
expect_status 0
expect_output "pnpm test:smoke in e2e"
expect_call "keyvault secret show --vault-name cb-dev-kv-abc123 --name persona-cora-password --query value --output tsv"
end

begin "spin-up stops with exit 3 when the vault has no demo-reset client secret, before any deployment (#99)"
spin_up_state
echo synthetic-data-client-secret >"$FAKE_AZ_STATE/missing-secrets"
spin_up dev
expect_status 3
expect_output "has no secret 'synthetic-data-client-secret'"
expect_output "infra/entra/README.md"
expect_call "keyvault secret show --vault-name cb-dev-kv-abc123 --name synthetic-data-client-secret --query id --output tsv"
expect_no_call "deploy-bff-migrator|^aspire deploy|job start|traffic set"
end

begin "spin-up of a torn-down environment skips PostgreSQL and continues"
spin_up_state
echo false >"$FAKE_AZ_STATE/group-exists"
spin_up dev
expect_status 0
expect_no_call "postgres flexible-server"
expect_call "aspire deploy $aspire_args"
end

begin "spin-up writes the BFF's URL to GITHUB_OUTPUT"
spin_up_state
run env PATH="$fakes:$PATH" "${deploy_env[@]}" GITHUB_OUTPUT="$work/spin-up-output" "$scripts/spin-up.sh" dev
expect_status 0
grep -q -x -F "url=https://bff.example.azurecontainerapps.io" "$work/spin-up-output" || fail "GITHUB_OUTPUT: $(cat "$work/spin-up-output" 2>/dev/null)"
end

begin "spin-up rejects an invalid environment or option without calling anything"
spin_up Prod
expect_status 2
spin_up dev --yes
expect_status 2
[ ! -s "$FAKE_AZ_LOG" ] || fail "something was called: $(cat "$FAKE_AZ_LOG")"
end

echo
echo "$passed passed, $failed failed."
[ "$failed" -eq 0 ]
