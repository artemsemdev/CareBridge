#!/usr/bin/env bash
# Checks that the committed Helm chart (deploy/kubernetes/chart) is exactly what the AppHost's Kubernetes target
# generates (#116, docs/deployment/kubernetes.md), that it lints, and that the chart rendered with the kind deployment's
# values, and the kind manifests next to it, are valid Kubernetes objects. Needs no cluster: 'aspire publish' only
# writes files, and the schemas come from kubeconform's schema repository.
#
#   scripts/ci/verify-kubernetes-manifests.sh            # regenerate into a temp directory, diff, lint, validate
#   scripts/ci/verify-kubernetes-manifests.sh --update   # regenerate deploy/kubernetes/chart in place (commit the
#                                                        # result), then check it
#
# Requirements: the .NET SDK, python3 and the Aspire CLI ('aspire' on PATH, or installed in ~/.aspire/bin or
# ~/.dotnet/tools; CI installs it with scripts/ci/install-aspire-cli.sh). Helm and kubeconform are downloaded at pinned
# versions and verified against their SHA-256 (scripts/ci/kubernetes-tools.sh).
#
# Exit codes: 0 clean, 1 drift, lint or validation errors, 2 usage or missing tools.
set -euo pipefail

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

committed="deploy/kubernetes/chart"
kind_manifests="deploy/kubernetes/kind"
apphost="src/AppHost/CareBridge.AppHost/CareBridge.AppHost.csproj"
# The Kubernetes version of the schemas: the kind node's (deploy/kubernetes/kind/cluster.yaml).
kubernetes_version="1.37.0"

work="$(mktemp -d "${TMPDIR:-/tmp}/carebridge-kubernetes.XXXXXX")"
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

aspire_cli="$(find_aspire)"
tools_bin="$(scripts/ci/kubernetes-tools.sh)"
export PATH="$tools_bin:$PATH"

echo "Generating the Helm chart (aspire publish, AppHost:PublishTarget=Kubernetes)..."
generated="$work/out"
publish_log="$work/publish.log"
if ! AppHost__PublishTarget=Kubernetes ASPIRE_CLI_TELEMETRY_OPTOUT=true "$aspire_cli" publish \
  --apphost "$apphost" \
  --output-path "$generated" \
  --non-interactive --nologo >"$publish_log" 2>&1; then
  cat "$publish_log" >&2
  echo "aspire publish failed." >&2
  exit 1
fi

if [ "$update" = true ]; then
  rm -rf "$committed"
  mkdir -p "$committed"
  cp -R "$generated"/. "$committed"/
  echo "Updated $committed from the AppHost. Review it with 'git diff -- $committed' and commit it with the AppHost change."
else
  if ! diff -ru "$committed" "$generated" >"$work/drift.diff"; then
    cat "$work/drift.diff"
    {
      echo
      echo "deploy/kubernetes/chart has drifted from the AppHost: the committed chart is not what 'aspire publish' with"
      echo "AppHost:PublishTarget=Kubernetes generates. The diff above shows committed (-) against generated (+). Never edit"
      echo "the chart by hand; change the AppHost (src/AppHost) and regenerate:"
      echo
      echo "  scripts/ci/verify-kubernetes-manifests.sh --update"
      echo
      echo "then commit deploy/kubernetes/chart together with the AppHost change (docs/deployment/kubernetes.md)."
    } >&2
    if [ -n "${GITHUB_STEP_SUMMARY:-}" ]; then
      {
        echo "### Kubernetes chart drift"
        echo
        echo "\`deploy/kubernetes/chart\` is not what the AppHost generates. Run \`scripts/ci/verify-kubernetes-manifests.sh --update\` and commit the result."
        echo
        echo '```diff'
        cat "$work/drift.diff"
        echo '```'
      } >>"$GITHUB_STEP_SUMMARY"
    fi
    exit 1
  fi
  echo "deploy/kubernetes/chart matches the AppHost."
fi

# The values the kind deployment sets, with placeholders for its generated secrets: every value the templates read is
# set, as in a real install (scripts/ci/kind-deploy.sh fails on a value it does not know).
values="$work/values.json"
scripts/ci/kind-deploy.sh values "$values"

echo "Linting the chart (helm lint --strict)..."
helm lint --strict "$committed" --values "$values"

echo "Validating the rendered chart and the kind manifests against the Kubernetes $kubernetes_version schemas (kubeconform)..."
helm template carebridge "$committed" --namespace carebridge --values "$values" >"$work/rendered.yaml"
kubeconform -strict -summary -kubernetes-version "$kubernetes_version" \
  "$work/rendered.yaml" "$kind_manifests/dependencies.yaml" "$kind_manifests/edge.yaml"
echo "The chart and the kind manifests are valid."
