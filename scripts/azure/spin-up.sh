#!/usr/bin/env bash
# Brings one CareBridge environment up again (#97, ADR-017 cost guardrail 5): after teardown.sh, or after a period with
# the PostgreSQL server stopped. It reuses the deployment scripts, in the order of a first deployment
# (docs/deployment/azure.md, "First deployment of an environment"):
#
#   1. start the PostgreSQL server if the stop schedule has stopped it (postgres-power.sh; nothing when torn down)
#   2. provision the Key Vault (deploy.sh --key-vault-only)
#   3. check that the vault holds the BFF's client secret, which infra/entra/setup-entra.ps1 writes, and the demo-reset
#      job's (synthetic-data-client-secret, #99), which is written by hand (infra/entra/README.md). A torn-down
#      environment's vault is purged, so after a teardown the script stops here (exit 3) with what to run; run it
#      again afterwards
#   4. deploy and run the migration jobs (deploy.sh --migration-jobs, run-migration-jobs.sh)
#   5. deploy everything (deploy.sh), send the traffic to the new revisions and wait until they are healthy
#   6. probe the BFF, and with --smoke run the Playwright @smoke tests against it (post-deploy-smoke.sh)
#
#   scripts/azure/spin-up.sh <env> [--smoke]
#
#   <env>     dev or demo (2-8 lowercase letters or digits)
#   --smoke   run the @smoke tests after the health probes (needs pnpm and Chromium, and the BFF's redirect URIs
#             registered by setup-entra.ps1 -BffUrl)
#
# Environment: the variables of deploy.sh (AZURE_SUBSCRIPTION_ID, the CAREBRIDGE_* values, optional AZURE_RESOURCE_GROUP
# and AZURE_LOCATION), and
#   AZ               the Azure CLI to run (default: az); the tests point it at a fake (scripts/azure/tests)
#   HEALTH_TIMEOUT   seconds to wait for healthy revisions (default 600)
#   GITHUB_OUTPUT    when set (GitHub Actions), the BFF's URL is written to it as 'url'
#
# Exit status: 0 when the environment is up, 2 for wrong usage or a missing prerequisite, 3 when the Key Vault lacks
# the BFF's or the demo reset's client secret, 1 when a step fails.
#
# Status: a reference for your own subscription. This project does not deploy to Azure, so the script has never run
# against it (out of scope); it is tested against a fake 'az' and a fake 'aspire' (scripts/azure/tests/cd-scripts.test.sh).
# See docs/deployment/azure.md, "How it is verified locally".
set -euo pipefail

usage() {
  echo "Usage: $0 <env> [--smoke]   (env: 2-8 lowercase letters or digits, for example dev or demo)" >&2
  exit 2
}

[ $# -ge 1 ] || usage
environment="$1"
shift
smoke=false
for argument in "$@"; do
  case "$argument" in
    --smoke) smoke=true ;;
    *) usage ;;
  esac
done

if ! printf '%s' "$environment" | grep -Eq '^[a-z][a-z0-9]{1,7}$'; then
  usage
fi

scripts="$(cd "$(dirname "${BASH_SOURCE[0]}")" && pwd)"
az_cli="${AZ:-az}"
resource_group="${AZURE_RESOURCE_GROUP:-cb-$environment-rg}"
client_secret=bff-oidc-client-secret
demo_reset_secret=synthetic-data-client-secret

step() {
  echo
  echo "== $*"
}

step "1/6 PostgreSQL: start the server if the stop schedule has stopped it"
"$scripts/postgres-power.sh" "$resource_group" start

step "2/6 Key Vault"
"$scripts/deploy.sh" "$environment" --key-vault-only

step "3/6 The client secrets in the Key Vault"
vault="$("$az_cli" keyvault list --resource-group "$resource_group" \
  --query "[?tags.\"aspire-resource-name\"=='keyvault'].name | [0]" --output tsv)"
if [ -z "$vault" ]; then
  echo "No Key Vault tagged aspire-resource-name=keyvault in $resource_group after step 2." >&2
  exit 1
fi
# Only the secret's ID is printed, never its value.
if ! "$az_cli" keyvault secret show --vault-name "$vault" --name "$client_secret" --query id --output tsv >/dev/null 2>&1; then
  cat >&2 <<EOF
The Key Vault $vault has no secret '$client_secret' yet (a new or purged vault, for example after teardown.sh).
Write it, with the persona passwords, then run this script again:

  pwsh infra/entra/setup-entra.ps1 -TenantId <external tenant ID> -Environment $environment -SubscriptionId <subscription ID> -KeyVaultName $vault

(see infra/entra/README.md).

The BFF reads its client secret from the vault, so the full deployment cannot succeed without it.
EOF
  exit 3
fi
echo "$vault holds $client_secret."
if ! "$az_cli" keyvault secret show --vault-name "$vault" --name "$demo_reset_secret" --query id --output tsv >/dev/null 2>&1; then
  cat >&2 <<EOF
The Key Vault $vault has no secret '$demo_reset_secret' yet: the client secret of the synthetic data generator's app
registration, which the demo-reset job reads (#99). Create the secret in the external tenant and write it into the vault,
then run this script again:

  az keyvault secret set --vault-name $vault --name $demo_reset_secret --file <file with the secret> --encoding utf-8

(see infra/entra/README.md, "Synthetic data generator").
EOF
  exit 3
fi
echo "$vault holds $demo_reset_secret."

step "4/6 Migration jobs"
"$scripts/deploy.sh" "$environment" --migration-jobs
"$scripts/run-migration-jobs.sh" "$resource_group"

step "5/6 Everything else (aspire deploy), then the traffic to the new revisions"
"$scripts/deploy.sh" "$environment"
"$scripts/revisions.sh" activate "$resource_group"
"$scripts/revisions.sh" wait-healthy "$resource_group" --timeout "${HEALTH_TIMEOUT:-600}"
bff_url="$("$scripts/revisions.sh" url "$resource_group" bff)"
if [ -n "${GITHUB_OUTPUT:-}" ]; then
  echo "url=$bff_url" >>"$GITHUB_OUTPUT"
fi

if [ "$smoke" = true ]; then
  step "6/6 Health probes and @smoke tests"
  "$scripts/post-deploy-smoke.sh" "$resource_group" "$bff_url"
else
  step "6/6 Health probes"
  "$scripts/post-deploy-smoke.sh" "$resource_group" "$bff_url" --probes-only
fi

echo
echo "Environment $environment is up: $bff_url"
