#!/usr/bin/env bash
# Post-deployment checks of one environment (#59): health probes against the BFF's public URL, then the Playwright
# @smoke tests of tests/e2e against it (E2E_BASE_URL), signing the demo personas in through Microsoft Entra External ID.
# The deploy workflow rolls the environment back when this script fails.
#
#   scripts/azure/post-deploy-smoke.sh <resource-group> <bff-url> [--probes-only] [--dry-run]
#
#   --probes-only   run the health probes only (no Key Vault, no browser)
#   --dry-run       print what would run; probe nothing, read no secret
#
# The persona passwords come from the environment's Key Vault, where infra/entra/setup-entra.ps1 stored them as
# persona-<user name>-password (the user names of infra/keycloak/carebridge-realm.json). They are masked in the GitHub
# Actions log before use, handed to Playwright as E2E_PASSWORD_<NAME> in this process only, and never written to a file.
# The signed-in identity needs Key Vault Secrets User on the vault (docs/deployment/ci-cd.md, "One-time setup").
#
# Expects tests/e2e to be installed (pnpm install, Chromium): the deploy workflow runs .github/actions/prepare-e2e.
#
# Environment:
#   AZ                    the Azure CLI to run (default: az)
#   PNPM                  pnpm to run (default: pnpm)
#   CURL                  curl to run (default: curl)
#   PROBE_TIMEOUT         seconds the health probes may take in total (default 300)
#
# Status: a reference for your own subscription. This project does not deploy to Azure, so the script has never run
# against it (out of scope); it is tested against a fake 'az' (scripts/azure/tests/cd-scripts.test.sh). See
# docs/deployment/azure.md, "How it is verified locally".
set -euo pipefail

usage() {
  echo "Usage: $0 <resource-group> <bff-url> [--probes-only] [--dry-run]" >&2
  exit 2
}

[ $# -ge 2 ] || usage
resource_group="$1"
bff_url="${2%/}"
shift 2
probes_only=false
dry_run=false
for argument in "$@"; do
  case "$argument" in
    --probes-only) probes_only=true ;;
    --dry-run) dry_run=true ;;
    *) usage ;;
  esac
done
case "$bff_url" in
  https://*) ;;
  *) echo "The BFF URL must start with https:// (got '$bff_url')." >&2; exit 2 ;;
esac

repo_root="$(cd "$(dirname "${BASH_SOURCE[0]}")/../.." && pwd)"
az_cli="${AZ:-az}"
pnpm_cli="${PNPM:-pnpm}"
curl_cli="${CURL:-curl}"
probe_timeout="${PROBE_TIMEOUT:-300}"

# 1. Health probes: liveness, then readiness (the BFF's database), each retried until the deadline.
probe() {
  local path="$1" deadline status
  deadline=$((SECONDS + probe_timeout))
  while :; do
    status="$("$curl_cli" --silent --output /dev/null --write-out '%{http_code}' --max-time 15 "$bff_url$path" || true)"
    if [ "$status" = "200" ]; then
      echo "GET $bff_url$path: 200"
      return 0
    fi
    if [ "$SECONDS" -ge "$deadline" ]; then
      echo "::error::GET $bff_url$path answered ${status:-nothing}, expected 200 (waited $probe_timeout s)." >&2
      return 1
    fi
    sleep 5
  done
}

if [ "$dry_run" = true ]; then
  echo "DRY-RUN: probe $bff_url/health/live and $bff_url/health/ready"
else
  probe /health/live
  probe /health/ready
fi

if [ "$probes_only" = true ]; then
  exit 0
fi

# 2. The persona passwords from the environment's Key Vault (the one Aspire tagged as its 'keyvault' resource).
vault="$("$az_cli" keyvault list --resource-group "$resource_group" \
  --query "[?tags.\"aspire-resource-name\"=='keyvault'].name | [0]" --output tsv)"
if [ -z "$vault" ] || [ "$vault" = "None" ]; then
  echo "::error::No Key Vault tagged aspire-resource-name=keyvault in $resource_group." >&2
  exit 1
fi

# Exported, not passed as arguments, so that no password appears on a command line.
export E2E_BASE_URL="$bff_url" E2E_IDENTITY_PROVIDER=entra E2E_LEGACY=false CI=true
while IFS= read -r user; do
  [ -n "$user" ] || continue
  secret="persona-$(printf '%s' "$user" | tr -c 'a-z0-9' '-')-password"
  variable="E2E_PASSWORD_$(printf '%s' "$user" | tr -c 'A-Za-z0-9' '_' | tr '[:lower:]' '[:upper:]')"
  if [ "$dry_run" = true ]; then
    echo "DRY-RUN: $variable from $vault/$secret"
    continue
  fi
  value="$("$az_cli" keyvault secret show --vault-name "$vault" --name "$secret" --query value --output tsv)"
  if [ -z "$value" ]; then
    echo "::error::Key Vault secret $secret in $vault is empty or missing; run infra/entra/setup-entra.ps1." >&2
    exit 1
  fi
  if [ "${GITHUB_ACTIONS:-}" = "true" ]; then
    echo "::add-mask::$value"
  fi
  export "$variable=$value"
done < <(jq -r '.users[] | select(.serviceAccountClientId == null) | .username' "$repo_root/infra/keycloak/carebridge-realm.json")

# 3. The @smoke tests against the environment. Nothing is started or stopped: the global setup only waits until the
# environment is ready (tests/e2e/README.md, "Against a running environment").
if [ "$dry_run" = true ]; then
  echo "DRY-RUN: (cd tests/e2e && $pnpm_cli test:smoke) with E2E_BASE_URL=$bff_url E2E_IDENTITY_PROVIDER=entra"
  exit 0
fi
cd "$repo_root/tests/e2e"
"$pnpm_cli" test:smoke
