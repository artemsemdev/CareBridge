#!/usr/bin/env bash
# Provisions (or updates) one CareBridge environment in Azure with 'aspire deploy' (#57, ADR-017).
#
#   scripts/azure/deploy.sh <env> [--dry-run]
#
#   <env>       dev or demo (2-8 lowercase letters or digits; it becomes part of every resource name)
#   --dry-run   check the prerequisites and print the command, but do not deploy
#
# Required environment variables:
#   AZURE_SUBSCRIPTION_ID          subscription to deploy into (passed to Aspire as Azure__SubscriptionId)
#   CAREBRIDGE_BUDGET_ALERT_EMAIL  address that receives the budget alerts (Aspire parameter budget-alert-email)
#   CAREBRIDGE_BFF_OIDC_AUTHORITY  the BFF's OIDC authority, the Entra External ID tenant (parameter bff-oidc-authority)
#   Parameters__bff-oidc-client-secret  the BFF's client secret, read by Aspire straight from the environment so that
#                                  this script never puts it on a command line. Set it in the step's env: map in GitHub
#                                  Actions; #60 replaces it with a credential that needs no secret.
# Optional:
#   AZURE_LOCATION                 region (default in the AppHost: eastus)
#   AZURE_RESOURCE_GROUP           resource group (default in the AppHost: cb-<env>-rg)
#   CAREBRIDGE_BUDGET_MONTHLY_USD  monthly budget in whole US dollars (default in the AppHost: 50)
#
# Authentication: Aspire uses DefaultAzureCredential, so sign in first with 'az login' (locally) or azure/login with
# OpenID Connect (CI, #59). The signed-in identity needs Owner (or Contributor + User Access Administrator) on the
# subscription: the deployment creates the resource group and role assignments for the managed identities.
#
# Status: written for #57 but NOT yet run against Azure (no subscription was available); see docs/deployment/azure.md,
# "What is not verified yet".
set -euo pipefail

usage() {
  echo "Usage: $0 <env> [--dry-run]   (env: 2-8 lowercase letters or digits, for example dev or demo)" >&2
  exit 2
}

[ $# -ge 1 ] || usage
environment="$1"
shift
dry_run=false
for argument in "$@"; do
  case "$argument" in
    --dry-run) dry_run=true ;;
    *) usage ;;
  esac
done

if ! printf '%s' "$environment" | grep -Eq '^[a-z][a-z0-9]{1,7}$'; then
  usage
fi

repo_root="$(cd "$(dirname "${BASH_SOURCE[0]}")/../.." && pwd)"
cd "$repo_root"

if [ -z "${AZURE_SUBSCRIPTION_ID:-}" ]; then
  echo "Set AZURE_SUBSCRIPTION_ID to the subscription to deploy into." >&2
  exit 2
fi
if [ -z "${CAREBRIDGE_BUDGET_ALERT_EMAIL:-}" ]; then
  echo "Set CAREBRIDGE_BUDGET_ALERT_EMAIL to the address that receives the budget alerts." >&2
  exit 2
fi
if [ -z "${CAREBRIDGE_BFF_OIDC_AUTHORITY:-}" ]; then
  echo "Set CAREBRIDGE_BFF_OIDC_AUTHORITY to the BFF's OIDC authority (the Entra External ID tenant)." >&2
  exit 2
fi
if [ -z "$(printenv 'Parameters__bff-oidc-client-secret' || true)" ]; then
  echo "Set the environment variable Parameters__bff-oidc-client-secret to the BFF's client secret." >&2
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
# through 'env'. Nothing secret is passed here: the BFF's client secret is inherited from the environment.
settings=(
  "Azure__SubscriptionId=$AZURE_SUBSCRIPTION_ID"
  "Parameters__budget-alert-email=$CAREBRIDGE_BUDGET_ALERT_EMAIL"
  "Parameters__bff-oidc-authority=$CAREBRIDGE_BFF_OIDC_AUTHORITY"
)
if [ -n "${AZURE_LOCATION:-}" ]; then
  settings+=("Azure__Location=$AZURE_LOCATION")
fi
if [ -n "${AZURE_RESOURCE_GROUP:-}" ]; then
  settings+=("Azure__ResourceGroup=$AZURE_RESOURCE_GROUP")
fi
if [ -n "${CAREBRIDGE_BUDGET_MONTHLY_USD:-}" ]; then
  settings+=("Parameters__budget-monthly-usd=$CAREBRIDGE_BUDGET_MONTHLY_USD")
fi

command=(
  "$aspire_cli" deploy
  --apphost src/AppHost/CareBridge.AppHost/CareBridge.AppHost.csproj
  --environment "$environment"
  --non-interactive
)

echo "Deploying environment '$environment' to subscription $AZURE_SUBSCRIPTION_ID" \
  "(resource group ${AZURE_RESOURCE_GROUP:-cb-$environment-rg}, region ${AZURE_LOCATION:-eastus})."

if [ "$dry_run" = true ]; then
  echo "Dry run; would run:"
  printf '  env'
  # Print the setting names only, not their values.
  for setting in "${settings[@]}"; do
    printf ' %s=...' "${setting%%=*}"
  done
  printf ' %s' "${command[@]}"
  printf '\n'
  exit 0
fi

env "${settings[@]}" ASPIRE_CLI_TELEMETRY_OPTOUT=true "${command[@]}"
