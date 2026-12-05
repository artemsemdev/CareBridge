#!/usr/bin/env bash
# Provisions (or updates) one CareBridge environment in Azure with 'aspire deploy' (#57, #60, ADR-017).
#
#   scripts/azure/deploy.sh <env> [--key-vault-only | --migration-jobs] [--dry-run]
#
#   <env>             dev or demo (2-8 lowercase letters or digits; it becomes part of every resource name)
#   --key-vault-only  provision only the environment's Key Vault ('aspire do provision-keyvault'), the first step of a
#                     new environment: infra/entra/setup-entra.ps1 then writes the BFF's client secret and the persona
#                     passwords into it, and the full deployment reads the client secret from there
#   --migration-jobs  build and push only the migrators' images and provision their Container Apps jobs
#                     ('aspire do deploy-<name>' for each job that scripts/azure/run-migration-jobs.sh --list prints),
#                     with the infrastructure they need. No app gets a new revision. The deploy workflow (#59) runs
#                     this, then the jobs (run-migration-jobs.sh), then the full deployment, so the schema is migrated
#                     before the apps that use it change.
#   --dry-run         check the prerequisites and print the command, but do not deploy
#
# Required environment variables (all of them for a full deployment; AZURE_SUBSCRIPTION_ID only for --key-vault-only,
# which passes the others on when they are set):
#   AZURE_SUBSCRIPTION_ID                       subscription to deploy into (Aspire's Azure__SubscriptionId)
#   CAREBRIDGE_BFF_OIDC_AUTHORITY               the BFF's OIDC authority in the external tenant,
#                                               https://<subdomain>.ciamlogin.com/<tenant ID>/v2.0 (bff-oidc-authority)
#   CAREBRIDGE_BFF_OIDC_CLIENT_ID               the BFF app registration's client ID (bff-oidc-client-id)
#   CAREBRIDGE_ENTRA_TENANT_ID                  the external tenant's ID, part of every API scope and of the issuer the
#                                               context APIs accept (entra-tenant-id)
#   CAREBRIDGE_CARE_MANAGEMENT_API_CLIENT_ID    the care-management API app registration's client ID, the audience its
#                                               tokens carry (care-management-api-client-id); one such variable per
#                                               context API in the AppHost, CAREBRIDGE_<CONTEXT>_API_CLIENT_ID
#   CAREBRIDGE_MONITORING_API_CLIENT_ID         the monitoring API app registration's client ID (monitoring-api-client-id)
#   CAREBRIDGE_COORDINATION_API_CLIENT_ID       the coordination API app registration's client ID
#                                               (coordination-api-client-id)
#   CAREBRIDGE_NOTIFICATIONS_API_CLIENT_ID      the notifications API app registration's client ID
#                                               (notifications-api-client-id)
#   CAREBRIDGE_AUDIT_API_CLIENT_ID              the audit API app registration's client ID (audit-api-client-id)
#   CAREBRIDGE_INSIGHTS_API_CLIENT_ID           the insights API app registration's client ID (insights-api-client-id)
#   CAREBRIDGE_SYNTHETIC_DATA_CLIENT_ID         the synthetic data generator's app registration client ID, the demo-reset
#                                               job's identity in the external tenant (synthetic-data-client-id, #99;
#                                               created by hand, infra/entra/README.md)
#   CAREBRIDGE_POSTGRES_ADMIN_GROUP_OBJECT_ID   object ID of the operators' group in the subscription's tenant that
#                                               becomes a PostgreSQL Entra administrator (postgres-admin-group-object-id)
#   CAREBRIDGE_POSTGRES_ADMIN_GROUP_NAME        that group's display name (postgres-admin-group-name)
# The CAREBRIDGE_BFF_*, CAREBRIDGE_ENTRA_* and CAREBRIDGE_*_API_CLIENT_ID values are printed by
# infra/entra/setup-entra.ps1. None of these values is a secret.
# Optional:
#   AZURE_LOCATION                 region (default in the AppHost: eastus)
#   AZURE_RESOURCE_GROUP           resource group (default in the AppHost: cb-<env>-rg)
#   CAREBRIDGE_BUDGET_MONTHLY_USD  monthly budget in whole US dollars (default in the AppHost: 100)
#   CAREBRIDGE_ALERT_EMAIL         address that receives the SLO burn-rate alerts, the two dead-letter alerts and
#                                  the budget alerts through the environment's action group (parameter alert-email, #96,
#                                  #97, #278); unset: the action group
#                                  has no receiver, the alerts show in the portal only and the budget e-mails the
#                                  resource group's owners
#   CAREBRIDGE_POSTGRES_AUTO_STOP  true or false (default false): stop the PostgreSQL server after demo hours and start it
#                                  before them (parameter postgres-auto-stop, #97). While it is stopped, the demo and
#                                  any deployment fail until postgres-power.sh start (spin-up.sh does this)
#
# No secret is passed to this script or to Aspire (#60): the apps reach PostgreSQL and Service Bus with their managed
# identities, and the BFF's client secret is a Key Vault reference that the container app resolves with the BFF's own
# identity. The secrets 'bff-oidc-client-secret' and 'synthetic-data-client-secret' (the demo-reset job's, #99) must exist
# in the vault before the full deployment, or the BFF's or the job's module fails; see docs/deployment/azure.md, "First
# deployment of an environment".
#
# Authentication: Aspire uses DefaultAzureCredential, so sign in first with 'az login' (locally) or azure/login with
# OpenID Connect (CI, #59). The signed-in identity needs Owner (or Contributor + User Access Administrator) on the
# subscription: the deployment creates the resource group and role assignments for the managed identities.
#
# Status: a reference for your own subscription. This project does not deploy to Azure, so the script has never run
# against it (out of scope); it is tested against a fake 'aspire' (scripts/azure/tests/cd-scripts.test.sh). See
# docs/deployment/azure.md, "How it is verified locally".
set -euo pipefail

usage() {
  echo "Usage: $0 <env> [--key-vault-only | --migration-jobs] [--dry-run]   (env: 2-8 lowercase letters or digits, for example dev or demo)" >&2
  exit 2
}

[ $# -ge 1 ] || usage
environment="$1"
shift
dry_run=false
key_vault_only=false
migration_jobs=false
for argument in "$@"; do
  case "$argument" in
    --dry-run) dry_run=true ;;
    --key-vault-only) key_vault_only=true ;;
    --migration-jobs) migration_jobs=true ;;
    *) usage ;;
  esac
done
if [ "$key_vault_only" = true ] && [ "$migration_jobs" = true ]; then
  usage
fi

if ! printf '%s' "$environment" | grep -Eq '^[a-z][a-z0-9]{1,7}$'; then
  usage
fi

repo_root="$(cd "$(dirname "${BASH_SOURCE[0]}")/../.." && pwd)"
cd "$repo_root"

# Each required variable with the Aspire setting it becomes.
required=(
  "CAREBRIDGE_BFF_OIDC_AUTHORITY:Parameters__bff-oidc-authority"
  "CAREBRIDGE_BFF_OIDC_CLIENT_ID:Parameters__bff-oidc-client-id"
  "CAREBRIDGE_ENTRA_TENANT_ID:Parameters__entra-tenant-id"
  # One per context API in the AppHost (WithCareBridgeIdentity adds the parameter <context>-api-client-id, #203).
  "CAREBRIDGE_CARE_MANAGEMENT_API_CLIENT_ID:Parameters__care-management-api-client-id"
  "CAREBRIDGE_MONITORING_API_CLIENT_ID:Parameters__monitoring-api-client-id"
  "CAREBRIDGE_COORDINATION_API_CLIENT_ID:Parameters__coordination-api-client-id"
  "CAREBRIDGE_NOTIFICATIONS_API_CLIENT_ID:Parameters__notifications-api-client-id"
  "CAREBRIDGE_AUDIT_API_CLIENT_ID:Parameters__audit-api-client-id"
  "CAREBRIDGE_INSIGHTS_API_CLIENT_ID:Parameters__insights-api-client-id"
  "CAREBRIDGE_SYNTHETIC_DATA_CLIENT_ID:Parameters__synthetic-data-client-id"
  "CAREBRIDGE_POSTGRES_ADMIN_GROUP_OBJECT_ID:Parameters__postgres-admin-group-object-id"
  "CAREBRIDGE_POSTGRES_ADMIN_GROUP_NAME:Parameters__postgres-admin-group-name"
)
optional=(
  "AZURE_LOCATION:Azure__Location"
  "AZURE_RESOURCE_GROUP:Azure__ResourceGroup"
  "CAREBRIDGE_BUDGET_MONTHLY_USD:Parameters__budget-monthly-usd"
  "CAREBRIDGE_ALERT_EMAIL:Parameters__alert-email"
  "CAREBRIDGE_POSTGRES_AUTO_STOP:Parameters__postgres-auto-stop"
)

if [ -z "${AZURE_SUBSCRIPTION_ID:-}" ]; then
  echo "Set AZURE_SUBSCRIPTION_ID to the subscription to deploy into." >&2
  exit 2
fi

missing=()
for entry in "${required[@]}"; do
  variable="${entry%%:*}"
  if [ -z "${!variable:-}" ]; then
    missing+=("$variable")
  fi
done
if [ "$key_vault_only" = false ] && [ ${#missing[@]} -gt 0 ]; then
  echo "Set these environment variables (see the header of $0): ${missing[*]}" >&2
  exit 2
fi

if [ -n "${CAREBRIDGE_BUDGET_ALERT_EMAIL:-}" ]; then
  echo "CAREBRIDGE_BUDGET_ALERT_EMAIL is no longer used (#97): the budget notifies the environment's action group." >&2
  echo "Set CAREBRIDGE_ALERT_EMAIL instead (it receives the budget and the SLO alerts) and unset CAREBRIDGE_BUDGET_ALERT_EMAIL." >&2
  exit 2
fi

case "${CAREBRIDGE_POSTGRES_AUTO_STOP:-}" in
  "" | true | false) ;;
  *)
    echo "CAREBRIDGE_POSTGRES_AUTO_STOP must be true or false, not '$CAREBRIDGE_POSTGRES_AUTO_STOP'." >&2
    exit 2
    ;;
esac

if [ -n "$(printenv 'Parameters__bff-oidc-client-secret' || true)" ]; then
  echo "Parameters__bff-oidc-client-secret is set, but the BFF's client secret is no longer a deployment parameter (#60)." >&2
  echo "Unset it; infra/entra/setup-entra.ps1 writes the secret into the environment's Key Vault." >&2
  exit 2
fi

if command -v aspire >/dev/null 2>&1; then
  aspire_cli="$(command -v aspire)"
elif [ -x "$HOME/.aspire/bin/aspire" ]; then
  aspire_cli="$HOME/.aspire/bin/aspire"
else
  echo "The Aspire CLI was not found. Install it as described in docs/developer/local-development.md." >&2
  exit 2
fi

# Configuration for the AppHost. Parameter names contain hyphens, which shell variables cannot, so they are passed
# through 'env'. Nothing here is secret.
settings=("Azure__SubscriptionId=$AZURE_SUBSCRIPTION_ID")
for entry in "${required[@]}" "${optional[@]}"; do
  variable="${entry%%:*}"
  if [ -n "${!variable:-}" ]; then
    settings+=("${entry#*:}=${!variable}")
  fi
done

apphost=src/AppHost/CareBridge.AppHost/CareBridge.AppHost.csproj
# One Aspire command per entry; each entry is a whitespace-free argument list joined with '|'.
commands=()
if [ "$key_vault_only" = true ]; then
  commands+=("do|provision-keyvault")
  what="the Key Vault of environment '$environment'"
elif [ "$migration_jobs" = true ]; then
  # 'deploy-<name>' is Aspire's per-resource deployment step: it provisions what the job needs (identity, roles, the
  # Container Apps environment and registry), builds and pushes its image and provisions the job, nothing else.
  while IFS= read -r job; do
    commands+=("do|deploy-$job")
  done < <(scripts/azure/run-migration-jobs.sh --list)
  if [ ${#commands[@]} -eq 0 ]; then
    echo "The AppHost publishes no migration job; nothing to deploy."
    exit 0
  fi
  what="the migration jobs of environment '$environment' (${#commands[@]})"
else
  commands+=("deploy")
  what="environment '$environment'"
fi

echo "Deploying $what to subscription $AZURE_SUBSCRIPTION_ID" \
  "(resource group ${AZURE_RESOURCE_GROUP:-cb-$environment-rg}, region ${AZURE_LOCATION:-eastus})."

for entry in "${commands[@]}"; do
  IFS='|' read -r -a verb <<<"$entry"
  command=("$aspire_cli" "${verb[@]}" --apphost "$apphost" --environment "$environment" --non-interactive)

  if [ "$dry_run" = true ]; then
    echo "Dry run; would run:"
    printf '  env'
    # Print the setting names only, not their values.
    for setting in "${settings[@]}"; do
      printf ' %s=...' "${setting%%=*}"
    done
    printf ' %s' "${command[@]}"
    printf '\n'
    continue
  fi

  env "${settings[@]}" ASPIRE_CLI_TELEMETRY_OPTOUT=true "${command[@]}"
done
