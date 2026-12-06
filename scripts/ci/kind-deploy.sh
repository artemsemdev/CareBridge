#!/usr/bin/env bash
# Deploys CareBridge's Helm chart (deploy/kubernetes/chart, #116) to a local kind cluster, with its dependencies, for the
# @smoke end-to-end tests (docs/deployment/kubernetes.md). The Kubernetes workflow (.github/workflows/kubernetes.yml)
# runs it; run it locally the same way:
#
#   scripts/ci/kind-deploy.sh cluster          # creates the kind cluster (deploy/kubernetes/kind/cluster.yaml)
#   scripts/ci/kind-deploy.sh images           # builds the chart's images from source and loads them into the cluster
#   scripts/ci/kind-deploy.sh deploy           # dependencies, then the chart (helm upgrade --install --wait), then the
#                                              # TLS edge; writes the E2E environment to artifacts/kind/e2e.env
#   scripts/ci/kind-deploy.sh logs [<dir>]     # every pod's log and the cluster's state, with the generated secrets
#                                              # redacted (default: artifacts/kind/logs)
#   scripts/ci/kind-deploy.sh delete           # deletes the cluster
#   scripts/ci/kind-deploy.sh values <file>    # writes a values file for the chart with placeholder secrets (the chart
#                                              # check renders the chart with it)
#
# Then, from tests/e2e: set -a; . ../../artifacts/kind/e2e.env; set +a; pnpm test:smoke
#
# Nothing is pulled from a registry for CareBridge itself: every image of the chart is built from this checkout with
# scripts/ci/container-images.sh (dotnet publish -t:PublishContainer; build the SPA first, for the BFF's image) and
# loaded into the node with `kind load`. Every password and client secret is generated when the script runs and kept
# in the cluster's Secrets and in artifacts/kind (gitignored, readable by the owner only), never in the repository.
# The BFF is on https://localhost:7100 and Keycloak on http://localhost:7180, as with `aspire run`: stop a running
# AppHost first.
#
# Environment:
#   CAREBRIDGE_IMAGE_TAG   tag of the chart's images (default: kind)
#   CAREBRIDGE_IMAGE_RID   runtime identifier of the images (default: linux-arm64 on an arm64 machine, else linux-x64)
#   KIND_CLUSTER_NAME      the cluster (default: carebridge)
#
# Requirements: Docker, the .NET SDK, python3, openssl; kind, helm and kubectl at the pinned versions
# (scripts/ci/kubernetes-tools.sh, which this script runs).
# Exit codes: 0 success, 1 a failed step, 2 usage or missing tools.
set -euo pipefail

usage() {
  echo "Usage: $0 cluster | images | deploy | logs [<dir>] | delete | values <file>" >&2
  exit 2
}

[ $# -ge 1 ] || usage
command="$1"

repo_root="$(cd "$(dirname "${BASH_SOURCE[0]}")/../.." && pwd)"
cd "$repo_root"

chart="deploy/kubernetes/chart"
kind_dir="deploy/kubernetes/kind"
out_dir="artifacts/kind"
secrets_file="$out_dir/generated-secrets"
namespace="carebridge"
release="carebridge"
cluster="${KIND_CLUSTER_NAME:-carebridge}"
tag="${CAREBRIDGE_IMAGE_TAG:-kind}"
case "$(uname -m)" in
  arm64 | aarch64) node_arch="arm64" ;;
  *) node_arch="amd64" ;;
esac
export CAREBRIDGE_IMAGE_TAG="$tag"
export CAREBRIDGE_IMAGE_RID="${CAREBRIDGE_IMAGE_RID:-linux-$([ "$node_arch" = arm64 ] && echo arm64 || echo x64)}"

# The addresses of the dependencies inside the cluster (deploy/kubernetes/kind/dependencies.yaml) and of the BFF.
bff_url="https://localhost:7100"
keycloak_authority="http://keycloak:8080/realms/carebridge"
# The Service Bus emulator's documented, fixed development key: not a secret (it accepts only this one).
messaging_connection="Endpoint=sb://servicebus-emulator;SharedAccessKeyName=RootManageSharedAccessKey;SharedAccessKey=SAS_KEY_VALUE;UseDevelopmentEmulator=true;"
smtp_connection="Endpoint=smtp://mailpit:1025"
sql_server_image="mcr.microsoft.com/mssql/server:2022-CU27-GDR2-ubuntu-22.04"
sql_edge_image="mcr.microsoft.com/azure-sql-edge:latest"

tools_bin="$(scripts/ci/kubernetes-tools.sh)"
export PATH="$tools_bin:$PATH"

require() {
  if ! command -v "$1" >/dev/null 2>&1; then
    echo "$1 is required for '$command'. $2" >&2
    exit 2
  fi
}

kube() {
  kubectl --context "kind-$cluster" --namespace "$namespace" "$@"
}

# Prints "<values key> <image name>" for every image of the chart: the parameters <key>_image of values.yaml, whose
# default is "<name>:latest".
chart_images() {
  sed -n 's/^    \([a-z_]*\)_image: "\([a-z0-9-]*\):latest"$/\1 \2/p' "$chart/values.yaml"
}

# A random value of 32 hexadecimal characters: alphanumeric, so it is safe in the realm file's JSON and in connection
# strings, and longer than the realm's password policy asks (15).
generate() {
  openssl rand -hex 16
}

# Writes the values file of the chart: the images, the dependencies' addresses and the secrets in the environment
# variables below. Every empty value of values.yaml must be one of the known keys, or one the publisher leaves empty
# because a template composes it (connection strings, ports, service addresses), so a new parameter of the AppHost
# fails here instead of deploying empty.
write_values() {
  local file="$1"
  CHART_VALUES="$chart/values.yaml" IMAGE_TAG="$tag" BFF_URL="$bff_url" KEYCLOAK_AUTHORITY="$keycloak_authority" \
    MESSAGING="$messaging_connection" SMTP="$smtp_connection" \
    python3 -I - "$file" <<'EOF'
import json
import os
import re
import sys

known = {
    ("config", "postgres_host"): "postgres",
    ("config", "postgres_username"): "postgres",
    ("config", "keycloak_authority"): os.environ["KEYCLOAK_AUTHORITY"],
    ("config", "bff_url"): os.environ["BFF_URL"],
    ("secrets", "postgres_password"): os.environ["POSTGRES_PASSWORD"],
    ("secrets", "keycloak_bff_secret"): os.environ["KEYCLOAK_BFF_SECRET"],
    ("secrets", "audit_db_runtime_password"): os.environ["AUDIT_DB_RUNTIME_PASSWORD"],
    ("secrets", "messaging"): os.environ["MESSAGING"],
    ("secrets", "mailpit"): os.environ["SMTP"],
}
# Values the publisher writes empty and no template reads as they are: the templates compose them from the others.
composed = re.compile(r"^(ConnectionStrings__.*|HTTP_PORTS|[A-Z_]+_HTTP|services__.*)$")

values = {}
unknown = []
section = resource = None
for line in open(os.environ["CHART_VALUES"], encoding="utf-8"):
    match = re.match(r"^(\s*)([^:\s]+):\s*(.*)$", line.rstrip("\n"))
    if not match:
        continue
    indent, key, value = len(match.group(1)), match.group(2), match.group(3)
    if indent == 0:
        section, resource = key, None
    elif indent == 2:
        resource = key
    elif indent == 4 and section == "parameters" and key == f"{resource}_image":
        name = re.fullmatch(r'"([a-z0-9-]+):latest"', value).group(1)
        values.setdefault(section, {}).setdefault(resource, {})[key] = f"carebridge-{name}:{os.environ['IMAGE_TAG']}"
    elif indent == 4 and value == '""':
        if (section, key) in known:
            values.setdefault(section, {}).setdefault(resource, {})[key] = known[(section, key)]
        elif not composed.match(key):
            unknown.append(f"{section}.{resource}.{key}")

if unknown:
    sys.exit("values.yaml has values that scripts/ci/kind-deploy.sh does not set: " + ", ".join(unknown))

with open(os.open(sys.argv[1], os.O_WRONLY | os.O_CREAT | os.O_TRUNC, 0o600), "w", encoding="utf-8") as file:
    json.dump(values, file, indent=2)
    file.write("\n")
EOF
}

cmd_cluster() {
  require docker "Install Docker and start it."
  if kind get clusters 2>/dev/null | grep -qx "$cluster"; then
    echo "The kind cluster '$cluster' exists."
    return
  fi
  kind create cluster --name "$cluster" --config "$kind_dir/cluster.yaml" --wait 120s
}

cmd_images() {
  require docker "Install Docker and start it."
  local name
  while read -r _ name; do
    scripts/ci/container-images.sh build "$name"
    kind load docker-image --name "$cluster" "carebridge-$name:$tag"
  done < <(chart_images)
}

# Waits for the rollout of every Deployment of a manifest; on failure, prints the pods' state and logs.
wait_for() {
  local deployment failed=false
  for deployment in "$@"; do
    if ! kube rollout status "deployment/$deployment" --timeout 10m; then
      failed=true
      kube describe "deployment/$deployment" >&2 || true
      kube logs "deployment/$deployment" --all-containers --tail 100 >&2 || true
    fi
  done
  if [ "$failed" = true ]; then
    echo "A dependency did not become ready; scripts/ci/kind-deploy.sh logs collects every log." >&2
    exit 1
  fi
}

cmd_deploy() {
  require openssl "Install OpenSSL."
  require dotnet "Install the .NET SDK pinned in global.json (for the development certificate)."
  mkdir -p "$out_dir"
  chmod 700 "$out_dir"

  local postgres_password keycloak_admin_password keycloak_bff_secret audit_password sql_password
  local cora dr_lee omar ava device_simulator synthetic_data secret
  postgres_password="$(generate)"
  keycloak_admin_password="$(generate)"
  keycloak_bff_secret="$(generate)"
  audit_password="$(generate)"
  # SQL Server's policy wants three of upper case, lower case, digits and symbols.
  sql_password="Sb-$(generate)-X"
  cora="$(generate)"
  dr_lee="$(generate)"
  omar="$(generate)"
  ava="$(generate)"
  device_simulator="$(generate)"
  synthetic_data="$(generate)"
  # Masked in the GitHub Actions log, and listed for 'logs', which redacts them from the files it collects.
  (
    umask 077
    printf '%s\n' "$postgres_password" "$keycloak_admin_password" "$keycloak_bff_secret" "$audit_password" \
      "$sql_password" "$cora" "$dr_lee" "$omar" "$ava" "$device_simulator" "$synthetic_data" >"$secrets_file"
  )
  if [ "${GITHUB_ACTIONS:-}" = true ]; then
    while IFS= read -r secret; do
      echo "::add-mask::$secret"
    done <"$secrets_file"
  fi

  echo "Creating the namespace, the dependencies' secrets and configuration..."
  kubectl --context "kind-$cluster" create namespace "$namespace" --dry-run=client --output yaml \
    | kubectl --context "kind-$cluster" apply --filename -
  apply_secret() {
    kube create secret generic "$@" --dry-run=client --output yaml | kube apply --filename - >/dev/null
  }
  apply_secret postgres --from-literal "password=$postgres_password"
  apply_secret keycloak --from-literal "admin-password=$keycloak_admin_password"
  apply_secret keycloak-realm \
    --from-literal "CAREBRIDGE_BFF_URL=$bff_url" \
    --from-literal "CAREBRIDGE_BFF_CLIENT_SECRET=$keycloak_bff_secret" \
    --from-literal "CAREBRIDGE_PERSONA_CORA_PASSWORD=$cora" \
    --from-literal "CAREBRIDGE_PERSONA_DR_LEE_PASSWORD=$dr_lee" \
    --from-literal "CAREBRIDGE_PERSONA_OMAR_PASSWORD=$omar" \
    --from-literal "CAREBRIDGE_PERSONA_AVA_PASSWORD=$ava" \
    --from-literal "CAREBRIDGE_DEVICE_SIMULATOR_CLIENT_SECRET=$device_simulator" \
    --from-literal "CAREBRIDGE_SYNTHETIC_DATA_CLIENT_SECRET=$synthetic_data"
  apply_secret servicebus-sql --from-literal "password=$sql_password"
  kube create configmap keycloak-realm-file --from-file carebridge-realm.json=infra/keycloak/carebridge-realm.json \
    --dry-run=client --output yaml | kube apply --filename - >/dev/null
  kube create configmap servicebus-emulator-config --from-file Config.json="$chart/servicebus-emulator-config.json" \
    --dry-run=client --output yaml | kube apply --filename - >/dev/null

  # The ASP.NET Core development certificate, which the browser of the E2E tests trusts (.github/actions/prepare-e2e).
  local tls="$out_dir/tls"
  rm -rf "$tls"
  mkdir -p "$tls"
  dotnet dev-certs https --export-path "$tls/tls.crt" --format PEM --no-password >/dev/null
  kube create secret tls edge-tls --cert "$tls/tls.crt" --key "$tls/tls.key" --dry-run=client --output yaml \
    | kube apply --filename - >/dev/null
  rm -rf "$tls"

  echo "Starting the dependencies (PostgreSQL, Keycloak, the Service Bus emulator, Mailpit)..."
  if [ "$node_arch" = arm64 ]; then
    sed "s|image: $sql_server_image|image: $sql_edge_image|" "$kind_dir/dependencies.yaml" | kube apply --filename -
  else
    kube apply --filename "$kind_dir/dependencies.yaml"
  fi
  wait_for postgres servicebus-sql servicebus-emulator keycloak mailpit

  echo "Installing the chart (the migrators run first, as Helm hooks)..."
  local values="$out_dir/values.json"
  POSTGRES_PASSWORD="$postgres_password" KEYCLOAK_BFF_SECRET="$keycloak_bff_secret" \
    AUDIT_DB_RUNTIME_PASSWORD="$audit_password" write_values "$values"
  if ! helm upgrade --install "$release" "$chart" --kube-context "kind-$cluster" --namespace "$namespace" \
    --values "$values" --wait --timeout 20m; then
    kube get pods,jobs --output wide >&2 || true
    echo "helm upgrade --install failed; scripts/ci/kind-deploy.sh logs collects every log." >&2
    exit 1
  fi

  echo "Starting the TLS edge of the BFF..."
  kube apply --filename "$kind_dir/edge.yaml"
  wait_for edge

  # The E2E tests sign in with the personas' passwords (tests/e2e, E2E_BASE_URL).
  local env_file="$out_dir/e2e.env"
  (
    umask 077
    {
      echo "E2E_BASE_URL=$bff_url"
      echo "E2E_PASSWORD_CORA=$cora"
      echo "E2E_PASSWORD_DR_LEE=$dr_lee"
      echo "E2E_PASSWORD_OMAR=$omar"
      echo "E2E_PASSWORD_AVA=$ava"
    } >"$env_file"
  )
  kube get pods --output wide
  echo "CareBridge runs on $bff_url. The E2E environment is in $env_file."
}

cmd_logs() {
  local dir="${1:-$out_dir/logs}" pod container
  mkdir -p "$dir"
  kubectl --context "kind-$cluster" get all,configmaps,events --all-namespaces --output wide >"$dir/cluster.txt" 2>&1 || true
  kube describe pods >"$dir/pods-describe.txt" 2>&1 || true
  helm status "$release" --kube-context "kind-$cluster" --namespace "$namespace" >"$dir/helm-status.txt" 2>&1 || true
  while read -r pod; do
    [ -n "$pod" ] || continue
    for container in $(kube get pod "$pod" --output 'jsonpath={.spec.containers[*].name}'); do
      kube logs "$pod" --container "$container" >"$dir/$pod.$container.log" 2>&1 || true
      kube logs "$pod" --container "$container" --previous >"$dir/$pod.$container.previous.log" 2>/dev/null \
        || rm -f "$dir/$pod.$container.previous.log"
    done
  done < <(kube get pods --output 'jsonpath={range .items[*]}{.metadata.name}{"\n"}{end}' 2>/dev/null || true)

  # Some containers log what they were given: the Service Bus emulator prints its SQL Server connection string, with
  # the password. Every value 'deploy' generated is replaced with *** in the collected files, so they can be uploaded
  # as a CI artifact.
  if [ -f "$secrets_file" ]; then
    python3 -I - "$secrets_file" "$dir" <<'EOF'
import pathlib
import sys

secrets = [line for line in pathlib.Path(sys.argv[1]).read_text(encoding="utf-8").splitlines() if line]
for path in pathlib.Path(sys.argv[2]).iterdir():
    text = path.read_text(encoding="utf-8", errors="replace")
    redacted = text
    for secret in secrets:
        redacted = redacted.replace(secret, "***")
    if redacted != text:
        path.write_text(redacted, encoding="utf-8")
EOF
  else
    echo "No $secrets_file: the generated values could not be redacted from $dir; do not share it." >&2
  fi
  echo "Wrote the cluster's state and logs to $dir."
}

cmd_delete() {
  kind delete cluster --name "$cluster"
  rm -f "$out_dir/e2e.env" "$out_dir/values.json" "$secrets_file"
}

case "$command" in
  cluster) cmd_cluster ;;
  images) cmd_images ;;
  deploy) cmd_deploy ;;
  logs) cmd_logs "${2:-}" ;;
  delete) cmd_delete ;;
  values)
    [ -n "${2:-}" ] || usage
    POSTGRES_PASSWORD=PLACEHOLDER KEYCLOAK_BFF_SECRET=PLACEHOLDER AUDIT_DB_RUNTIME_PASSWORD=PLACEHOLDER write_values "$2"
    ;;
  *) usage ;;
esac
