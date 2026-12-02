#!/usr/bin/env bash
# Checks that the committed Azure Bicep (infra/azure) is exactly what the AppHost generates, that it compiles and
# lints cleanly (#57, ADR-017), and that Trivy's Azure checks find nothing beyond the reviewed exceptions. Needs no
# Azure credentials: 'aspire publish' only writes files.
#
#   scripts/ci/verify-azure-infra.sh            # regenerate into a temp directory, diff, bicep build + lint, Trivy
#   scripts/ci/verify-azure-infra.sh --update   # regenerate infra/azure in place (commit the result), then check it
#
# Requirements: the .NET SDK and the Aspire CLI ('aspire' on PATH, or installed in ~/.aspire/bin or ~/.dotnet/tools;
# CI installs it with scripts/ci/install-aspire-cli.sh). The Bicep CLI is downloaded at the pinned version below and
# verified against its SHA-256 unless BICEP points at a binary. The security scan needs Trivy at the version pinned in
# .github/actions/install-trivy (CI installs it with that action); without it the scan is skipped with a notice, unless
# AZURE_INFRA_REQUIRE_TRIVY=true.
#
# Environment:
#   AZURE_INFRA_ENVIRONMENT   Aspire environment that infra/azure is generated for (default: dev)
#   BICEP                     Path of a Bicep CLI to use instead of the pinned download
#   TRIVY                     Path of the Trivy binary (default: trivy on PATH)
#   AZURE_INFRA_REQUIRE_TRIVY true: fail instead of skipping the scan when the pinned Trivy is missing (set in CI)
#
# Exit codes: 0 clean, 1 drift, Bicep diagnostics or Trivy findings, 2 usage or missing tools.
set -euo pipefail

# Pinned Bicep CLI (https://github.com/Azure/bicep/releases). To update: change the version and the four checksums
# (the "digest" of each asset: gh release view --repo Azure/bicep vX.Y.Z --json assets).
bicep_version="0.49.2"
bicep_sha256_linux_x64="0ab9de90c2493f206f8281bae74f9ee2d5ed3605548dab1adf41fef185e1f7c5"
bicep_sha256_linux_arm64="48d8f152bd78c8848a41a07ac2d12b573306d9329fc961a85354a98a95cc275e"
bicep_sha256_osx_x64="1403cd4b17178c40ee87a40222ce318a31a2b95db7bbcd964c03780cad89dc5e"
bicep_sha256_osx_arm64="8ae74a6cf9cbba0cb220c40cf0e955f98d59df950afab07c21b7bcb78c9c5d68"

usage() {
  echo "Usage: $0 [--update]" >&2
  exit 2
}

update=false
case "${1:-}" in
  "") ;;
  --update) update=true ;;
  *) usage ;;
esac

repo_root="$(cd "$(dirname "${BASH_SOURCE[0]}")/../.." && pwd)"
cd "$repo_root"

environment="${AZURE_INFRA_ENVIRONMENT:-dev}"
committed="infra/azure"
apphost="src/AppHost/CareBridge.AppHost/CareBridge.AppHost.csproj"

# Files in infra/azure that the AppHost does not generate.
hand_written="README.md"

# Bicep diagnostics in code that Aspire generates and CareBridge cannot change, as extended regular expressions.
# Every other warning or error fails the check. Keep this list short and explain each entry.
known_diagnostics=(
  # Aspire 17 declares userPrincipalId in the Container Apps environment module (for azd) without using it.
  'infra/azure/aca/aca\.bicep\([0-9]+,[0-9]+\) : Warning no-unused-params: Parameter "userPrincipalId" is declared but never used\.'
  # Every project's container app module takes the environment's default domain, used only when the app references
  # another app's endpoint; the BFF (#49) and the migrators do not.
  'infra/azure/[a-z0-9-]+/[a-z0-9-]+\.bicep\([0-9]+,[0-9]+\) : Warning no-unused-params: Parameter "aca_outputs_azure_container_apps_environment_default_domain" is declared but never used\.'
  # Every role-assignment module (one per project and resource it references: PostgreSQL, Key Vault, Service Bus)
  # declares location without using it: it creates only role assignments or a database role, nothing regional (#60).
  'infra/azure/[a-z0-9-]+-roles-[a-z0-9]+/[a-z0-9-]+-roles-[a-z0-9]+\.bicep\([0-9]+,[0-9]+\) : Warning no-unused-params: Parameter "location" is declared but never used\.'
)

work="$(mktemp -d "${TMPDIR:-/tmp}/carebridge-azure-infra.XXXXXX")"
trap 'rm -rf "$work"' EXIT

find_aspire() {
  if command -v aspire >/dev/null 2>&1; then
    command -v aspire
  elif [ -x "$HOME/.aspire/bin/aspire" ]; then
    echo "$HOME/.aspire/bin/aspire"
  elif [ -x "$HOME/.dotnet/tools/aspire" ]; then
    echo "$HOME/.dotnet/tools/aspire"
  else
    echo "The Aspire CLI was not found. Install it (docs/developer/local-development.md) or run scripts/ci/install-aspire-cli.sh." >&2
    exit 2
  fi
}

sha256_of() {
  if command -v sha256sum >/dev/null 2>&1; then
    sha256sum "$1" | cut -d ' ' -f 1
  else
    shasum -a 256 "$1" | cut -d ' ' -f 1
  fi
}

# Prints the path of the Bicep CLI: $BICEP, or the pinned release downloaded once into a cache directory.
find_bicep() {
  if [ -n "${BICEP:-}" ]; then
    echo "$BICEP"
    return
  fi

  local os arch asset expected cache binary
  case "$(uname -s)" in
    Linux) os="linux" ;;
    Darwin) os="osx" ;;
    *) echo "Unsupported OS $(uname -s): set BICEP to a Bicep CLI binary." >&2; exit 2 ;;
  esac
  case "$(uname -m)" in
    x86_64 | amd64) arch="x64" ;;
    arm64 | aarch64) arch="arm64" ;;
    *) echo "Unsupported architecture $(uname -m): set BICEP to a Bicep CLI binary." >&2; exit 2 ;;
  esac

  asset="bicep-$os-$arch"
  case "$asset" in
    bicep-linux-x64) expected="$bicep_sha256_linux_x64" ;;
    bicep-linux-arm64) expected="$bicep_sha256_linux_arm64" ;;
    bicep-osx-x64) expected="$bicep_sha256_osx_x64" ;;
    bicep-osx-arm64) expected="$bicep_sha256_osx_arm64" ;;
  esac

  cache="${XDG_CACHE_HOME:-$HOME/.cache}/carebridge/bicep/$bicep_version"
  binary="$cache/$asset"
  if [ ! -x "$binary" ] || [ "$(sha256_of "$binary")" != "$expected" ]; then
    mkdir -p "$cache"
    echo "Downloading Bicep CLI $bicep_version ($asset)..." >&2
    curl -fsSL --retry 3 -o "$binary.download" \
      "https://github.com/Azure/bicep/releases/download/v$bicep_version/$asset"
    if [ "$(sha256_of "$binary.download")" != "$expected" ]; then
      rm -f "$binary.download"
      echo "Checksum mismatch for $asset $bicep_version; refusing to use it." >&2
      exit 2
    fi
    chmod +x "$binary.download"
    mv "$binary.download" "$binary"
  fi
  echo "$binary"
}

aspire_cli="$(find_aspire)"
bicep="$(find_bicep)"

echo "Generating the Bicep for environment '$environment' (aspire publish)..."
generated="$work/out"
publish_log="$work/publish.log"
if ! ASPIRE_CLI_TELEMETRY_OPTOUT=true "$aspire_cli" publish \
  --apphost "$apphost" \
  --environment "$environment" \
  --output-path "$generated" \
  --non-interactive --nologo >"$publish_log" 2>&1; then
  cat "$publish_log" >&2
  echo "aspire publish failed." >&2
  exit 1
fi

if [ "$update" = true ]; then
  # Replace the generated files and keep the hand-written ones.
  mkdir -p "$committed"
  find "$committed" -mindepth 1 -not -name "$hand_written" -delete
  cp -R "$generated"/. "$committed"/
  echo "Updated $committed from the AppHost. Review it with 'git diff -- $committed' and commit it with the AppHost change."
else
  if ! diff -ru --exclude="$hand_written" "$committed" "$generated" >"$work/drift.diff"; then
    cat "$work/drift.diff"
    {
      echo
      echo "infra/azure has drifted from the AppHost: the committed Bicep is not what 'aspire publish --environment $environment' generates."
      echo "The diff above shows committed (-) against generated (+). Never edit infra/azure by hand; change the AppHost"
      echo "(src/AppHost/CareBridge.AppHost) and regenerate:"
      echo
      echo "  scripts/ci/verify-azure-infra.sh --update"
      echo
      echo "then commit infra/azure together with the AppHost change (docs/deployment/azure.md)."
    } >&2
    if [ -n "${GITHUB_STEP_SUMMARY:-}" ]; then
      {
        echo "### Azure infrastructure drift"
        echo
        echo "\`infra/azure\` is not what the AppHost generates. Run \`scripts/ci/verify-azure-infra.sh --update\` and commit the result."
        echo
        echo '```diff'
        cat "$work/drift.diff"
        echo '```'
      } >>"$GITHUB_STEP_SUMMARY"
    fi
    exit 1
  fi
  echo "infra/azure matches the AppHost."
fi

# Compile the whole deployment (main.bicep pulls in every module), then lint every file. Any diagnostic, warning or
# error, fails the check.
echo "Checking the Bicep with Bicep CLI $bicep_version..."
diagnostics="$work/diagnostics.txt"
: >"$diagnostics"
failed=false
"$bicep" build "$committed/main.bicep" --stdout >/dev/null 2>>"$diagnostics" || failed=true
while IFS= read -r file; do
  "$bicep" lint "$file" >>"$diagnostics" 2>&1 || failed=true
done < <(find "$committed" -name '*.bicep' | LC_ALL=C sort)

LC_ALL=C sort -u "$diagnostics" >"$work/unique.txt"
grep -v -E -f <(printf '%s\n' "${known_diagnostics[@]}") "$work/unique.txt" >"$work/unexpected.txt" || true

if [ "$failed" = true ] || [ -s "$work/unexpected.txt" ]; then
  cat "$work/unexpected.txt" >&2
  echo "Bicep build or lint reported the diagnostics above (exit status failed: $failed)." >&2
  exit 1
fi
if [ -s "$work/unique.txt" ]; then
  echo "Known diagnostics in Aspire-generated code (allowed, see known_diagnostics in $0):"
  cat "$work/unique.txt"
fi
echo "Bicep build and lint passed: no unexpected diagnostics."

# Security scan. Trivy has no Bicep parser, so every module is compiled to an ARM template, in the same folder layout
# (infra/azure/<module>/<module>.json), and scanned with Trivy's azure-arm misconfiguration checks. The checks embedded
# in the pinned Trivy binary are used (--skip-check-update), so the result changes only when the pin does. Every
# finding, of every severity, fails, except the reviewed exceptions under "misconfigurations" in .trivyignore.yaml,
# which name the module they apply to. Trivy's Azure checks cover few of the resource types used here (Key Vault,
# today); Bicep lint and the AppHost publish tests cover the rest.
trivy_version="$(sed -n '/^  version:/,/default:/ s/.*default: "\(.*\)"/\1/p' .github/actions/install-trivy/action.yml)"
trivy="${TRIVY:-trivy}"
if ! command -v "$trivy" >/dev/null 2>&1 || ! "$trivy" --version 2>/dev/null | grep -q "^Version: $trivy_version\$"; then
  if [ "${AZURE_INFRA_REQUIRE_TRIVY:-false}" = true ]; then
    echo "Trivy $trivy_version (.github/actions/install-trivy) is required for the security scan of infra/azure." >&2
    exit 2
  fi
  echo "Skipped the security scan: Trivy $trivy_version (.github/actions/install-trivy) is not installed; set TRIVY to its path."
  exit 0
fi

echo "Scanning the compiled templates with Trivy $trivy_version (azure-arm checks)..."
arm="$work/arm"
while IFS= read -r file; do
  mkdir -p "$arm/$(dirname "$file")"
  "$bicep" build "$file" --outfile "$arm/${file%.bicep}.json" 2>/dev/null
done < <(find "$committed" -mindepth 2 -name '*.bicep' | LC_ALL=C sort)
# --config: an empty file, so the repository's trivy.yaml (the filesystem scan's scanners) does not apply here.
: >"$work/trivy-empty.yaml"
if ! "$trivy" config --config "$work/trivy-empty.yaml" --misconfig-scanners azure-arm --skip-check-update \
  --ignorefile "$repo_root/.trivyignore.yaml" --exit-code 1 --quiet --format table "$arm" >"$work/trivy.txt" 2>&1; then
  cat "$work/trivy.txt" >&2
  echo "Trivy found misconfigurations in infra/azure (above; the paths are the modules' compiled ARM templates). Fix the" >&2
  echo "AppHost, or accept a deliberate design choice in .trivyignore.yaml with its reason (docs/deployment/azure.md)." >&2
  exit 1
fi
echo "Trivy: no misconfigurations in infra/azure beyond the reviewed exceptions in .trivyignore.yaml."
