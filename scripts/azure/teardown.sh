#!/usr/bin/env bash
# Deletes one CareBridge environment from Azure completely (#57, ADR-017 cost guardrail 5): the budget, the Log
# Analytics workspace (force-deleted, so it is not kept soft-deleted for 14 days), the resource group with everything in
# it, and finally the soft-deleted Key Vault, which is purged so that its name and contents are really gone.
# The data is synthetic and reseeded on the next deployment (ADR-010, ADR-013), so nothing is lost.
#
#   scripts/azure/teardown.sh <env> [--confirm <resource-group> | --yes] [--dry-run]
#
#   <env>                       dev or demo
#   --confirm <resource-group>  confirm without a terminal (teardown.yml, #97): the name must be the resource group
#                               this run deletes, or the script stops before calling Azure at all
#   --yes                       do not ask for confirmation
#   --dry-run                   list what would be deleted, delete nothing
#
# Optional environment variables:
#   AZURE_SUBSCRIPTION_ID   subscription (default: the Azure CLI's current subscription)
#   AZURE_RESOURCE_GROUP    resource group (default: cb-<env>-rg, the AppHost's convention)
#
# Requires the Azure CLI, signed in ('az login', or azure/login with OpenID Connect in CI) with permission to delete
# the resource group and purge Key Vaults (Owner or Contributor on the subscription; purging needs
# Microsoft.KeyVault/locations/deletedVaults/purge/action, which Contributor includes).
#
# Status: a reference for your own subscription. This project does not deploy to Azure, so the script has never run
# against it (out of scope); it is tested against a fake 'az' (scripts/azure/tests/cd-scripts.test.sh). See
# docs/deployment/azure.md, "How it is verified locally".
set -euo pipefail

usage() {
  echo "Usage: $0 <env> [--confirm <resource-group> | --yes] [--dry-run]   (env: 2-8 lowercase letters or digits, for example dev or demo)" >&2
  exit 2
}

[ $# -ge 1 ] || usage
environment="$1"
shift
assume_yes=false
dry_run=false
confirmation=""
confirm_given=false
while [ $# -gt 0 ]; do
  case "$1" in
    --yes) assume_yes=true ;;
    --dry-run) dry_run=true ;;
    --confirm)
      [ $# -ge 2 ] || usage
      confirm_given=true
      confirmation="$2"
      shift
      ;;
    *) usage ;;
  esac
  shift
done

if ! printf '%s' "$environment" | grep -Eq '^[a-z][a-z0-9]{1,7}$'; then
  usage
fi
if [ "$confirm_given" = true ] && [ "$assume_yes" = true ]; then
  usage
fi

if ! command -v az >/dev/null 2>&1; then
  echo "The Azure CLI (az) is required: https://learn.microsoft.com/cli/azure/install-azure-cli" >&2
  exit 2
fi

resource_group="${AZURE_RESOURCE_GROUP:-cb-$environment-rg}"
budget="cb-$environment-budget"

# The non-interactive confirmation is checked before anything talks to Azure: a mistyped name deletes nothing.
if [ "$confirm_given" = true ]; then
  if [ "$confirmation" != "$resource_group" ]; then
    echo "The confirmation '$confirmation' is not the resource group this run would delete ($resource_group); nothing was deleted." >&2
    exit 2
  fi
  assume_yes=true
fi

subscription_args=()
if [ -n "${AZURE_SUBSCRIPTION_ID:-}" ]; then
  subscription_args=(--subscription "$AZURE_SUBSCRIPTION_ID")
fi

# Runs az with the selected subscription. Every call goes through here so the subscription cannot be forgotten.
# (The ${a[@]+...} form keeps an empty array from failing under 'set -u' in bash 3.2.)
az_sub() {
  az "$@" ${subscription_args[@]+"${subscription_args[@]}"}
}

if ! subscription_name="$(az_sub account show --query name --output tsv 2>/dev/null)"; then
  echo "Not signed in to Azure, or the subscription is not accessible. Run 'az login' first." >&2
  exit 2
fi

if [ "$(az_sub group exists --name "$resource_group")" != "true" ]; then
  echo "Resource group $resource_group does not exist in subscription '$subscription_name'."
  resource_group_exists=false
else
  resource_group_exists=true
fi

# Key Vaults are found by tag, so the vaults that an earlier, interrupted teardown left soft-deleted are purged too.
vault_query="[?tags.app=='carebridge' && tags.env=='$environment'].name"
deleted_vault_query="[?properties.tags.app=='carebridge' && properties.tags.env=='$environment'].[name, properties.location]"

echo "Environment:     $environment"
echo "Subscription:    $subscription_name"
echo "Resource group:  $resource_group"
if [ "$resource_group_exists" = true ]; then
  echo "Resources:"
  az_sub resource list --resource-group "$resource_group" --query "[].{name:name, type:type}" --output table
fi

if [ "$dry_run" = true ]; then
  echo "Soft-deleted Key Vaults that would be purged afterwards (tags app=carebridge, env=$environment):"
  az_sub keyvault list-deleted --resource-type vault --query "$deleted_vault_query" --output tsv
  echo "Dry run: nothing was deleted."
  exit 0
fi

if [ "$assume_yes" != true ]; then
  if [ ! -t 0 ]; then
    echo "Refusing to delete without confirmation: run interactively, or pass --confirm $resource_group or --yes." >&2
    exit 2
  fi
  printf 'This permanently deletes the %s environment. Type the resource group name (%s) to continue: ' "$environment" "$resource_group"
  read -r answer
  if [ "$answer" != "$resource_group" ]; then
    echo "Cancelled; nothing was deleted."
    exit 1
  fi
fi

if [ "$resource_group_exists" = true ]; then
  # The budget is an extension resource on the resource group; delete it explicitly so no orphan keeps alerting.
  if az_sub consumption budget show --budget-name "$budget" --resource-group "$resource_group" >/dev/null 2>&1; then
    echo "Deleting budget $budget..."
    az_sub consumption budget delete --budget-name "$budget" --resource-group "$resource_group"
  fi

  # A deleted workspace stays recoverable for 14 days and is restored, with its old data, when the same name is
  # created again. --force deletes it permanently.
  while IFS= read -r workspace; do
    [ -n "$workspace" ] || continue
    echo "Deleting Log Analytics workspace $workspace permanently..."
    az_sub monitor log-analytics workspace delete --resource-group "$resource_group" --workspace-name "$workspace" --force true --yes
  done < <(az_sub monitor log-analytics workspace list --resource-group "$resource_group" --query "[].name" --output tsv)

  vaults="$(az_sub keyvault list --resource-group "$resource_group" --query "$vault_query" --output tsv)"
  echo "Deleting resource group $resource_group (this takes several minutes)..."
  az_sub group delete --name "$resource_group" --yes
  echo "Resource group deleted. Key Vaults in it: ${vaults:-none}."
fi

# Purge the soft-deleted vaults (purge protection is off in this landing zone). Purging is what frees the vault name.
while IFS=$'\t' read -r vault location; do
  [ -n "$vault" ] || continue
  echo "Purging soft-deleted Key Vault $vault ($location)..."
  az_sub keyvault purge --name "$vault" --location "$location"
done < <(az_sub keyvault list-deleted --resource-type vault --query "$deleted_vault_query" --output tsv)

echo "Environment $environment is torn down."
echo "Left behind, at no charge: the backups of the deleted PostgreSQL server, which Azure keeps for five days."
echo "Recreate the environment with scripts/azure/deploy.sh $environment."
