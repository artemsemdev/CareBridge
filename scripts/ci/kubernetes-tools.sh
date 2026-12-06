#!/usr/bin/env bash
# Installs the pinned Kubernetes tools of the Helm chart checks and the kind deployment (#116,
# docs/deployment/kubernetes.md) and prints the directory that holds them, for PATH:
#
#   PATH="$(scripts/ci/kubernetes-tools.sh):$PATH"
#
# kind, Helm, kubectl and kubeconform are downloaded once into a cache directory, at the versions below, and each
# download is verified against its SHA-256 before it is used; a cached binary that no longer matches is downloaded
# again. Nothing is installed system-wide.
#
# Environment:
#   CAREBRIDGE_KUBERNETES_TOOLS_DIR  where the tools are kept (default: $XDG_CACHE_HOME/carebridge/kubernetes-tools,
#                                    or ~/.cache/carebridge/kubernetes-tools)
#
# Requirements: curl, tar. Linux or macOS, x64 or arm64.
# Exit codes: 0 success, 2 unsupported platform, failed download or checksum mismatch.
set -euo pipefail

# Pinned versions. To update one: change the version and its four checksums (the SHA-256 of each download, from the
# release's published checksums: kind's and kubeconform's GitHub releases, get.helm.sh/<file>.sha256sum and
# dl.k8s.io/release/<version>/bin/<os>/<arch>/kubectl.sha256).
kind_version="0.33.0"
kind_sha256_linux_amd64="aee6151561422756b764a4ae28e7f44cda5af5a9eead3cc9985112b1de8d8e0d"
kind_sha256_linux_arm64="20022bee6cfcd5086cb7234d218e3454e6090022f2a8f55d1fa7fcf42c3867a2"
kind_sha256_darwin_amd64="5a99f26f57246dc9319dd294803313197a0f34d33c525b3ea8b655db5916ece0"
kind_sha256_darwin_arm64="0c8c7dbe5e23594a198b786c4bc13dacc101fa6196b0cb0b23a1ca44e61f4b4f"

helm_version="4.3.2"
helm_sha256_linux_amd64="d1c0278d46beab79582d7e50f5b3dc206944ba8e577cde618513fd07daa53983"
helm_sha256_linux_arm64="df31cb61680ef728f82c770e5280dd565617bee6b039d37e85c677288be4bbb0"
helm_sha256_darwin_amd64="9e0068e9ae18c441d27388190ee7f53ae65eba44bfe910b40bdac44c4b51fa71"
helm_sha256_darwin_arm64="6f3421de3a8cc2ac578c8cfb33b8edde290dde2871bc1bab12e24f2e5caeaa90"

kubectl_version="1.37.3"
kubectl_sha256_linux_amd64="9a1b55af2795b25dd288dbef62387db9b5530087ab918d28c6ad067f2e3cb07c"
kubectl_sha256_linux_arm64="da160b41491cc5c5e575d78bb665810fb900f70fad666d834094b24ec56d304f"
kubectl_sha256_darwin_amd64="82db1bc2b466e9f46ed36d609d8c10523a425664e6e648a666df252b9502fe9e"
kubectl_sha256_darwin_arm64="7ac1234e7731e902e5ab2153e2ed29bbe7abddd7b0be5ffd94afb7df47da8f27"

kubeconform_version="0.8.0"
kubeconform_sha256_linux_amd64="9bc2bffbf71f261128533edaf912153948b7ff238f9a531ae6d34466ec287883"
kubeconform_sha256_linux_arm64="1f53fc8e81258197a35e8603054162a5af1de8c5af13746c71ab680d9534ed87"
kubeconform_sha256_darwin_amd64="71dbc87ac9f24099a62b93570e65aa06312ba6ac8aea63b7f86e9d999edf5a92"
kubeconform_sha256_darwin_arm64="f84f4dfbebf4a6b0b230385fa065a39ea35e02608c2b50d025dcf64775a69d67"

case "$(uname -s)" in
  Linux) os="linux" ;;
  Darwin) os="darwin" ;;
  *) echo "Unsupported OS $(uname -s)." >&2; exit 2 ;;
esac
case "$(uname -m)" in
  x86_64 | amd64) arch="amd64" ;;
  arm64 | aarch64) arch="arm64" ;;
  *) echo "Unsupported architecture $(uname -m)." >&2; exit 2 ;;
esac

root="${CAREBRIDGE_KUBERNETES_TOOLS_DIR:-${XDG_CACHE_HOME:-$HOME/.cache}/carebridge/kubernetes-tools}"
bin="$root/bin"
mkdir -p "$bin"

sha256_of() {
  if command -v sha256sum >/dev/null 2>&1; then
    sha256sum "$1" | cut -d ' ' -f 1
  else
    shasum -a 256 "$1" | cut -d ' ' -f 1
  fi
}

# Downloads a URL to a file and checks its SHA-256; removes it and fails on a mismatch.
download() {
  local url="$1" file="$2" expected="$3"
  echo "Downloading $url..." >&2
  if ! curl -fsSL --retry 3 -o "$file" "$url"; then
    rm -f "$file"
    echo "Could not download $url." >&2
    exit 2
  fi
  if [ "$(sha256_of "$file")" != "$expected" ]; then
    rm -f "$file"
    echo "Checksum mismatch for $url; refusing to use it." >&2
    exit 2
  fi
}

# Installs a tool as $bin/<name>, from the download whose checksum is expected, unless the pinned version is there. A
# marker next to the binary records the checksum it came from.
install_tool() {
  local name="$1" version="$2" expected="$3" url="$4" member="${5:-}"
  local binary="$bin/$name" marker="$root/$name.sha256" work
  if [ -x "$binary" ] && [ -f "$marker" ] && [ "$(cat "$marker")" = "$version $expected $(sha256_of "$binary")" ]; then
    return
  fi

  work="$(mktemp -d "${TMPDIR:-/tmp}/carebridge-$name.XXXXXX")"
  if [ -z "$member" ]; then
    download "$url" "$work/$name" "$expected"
  else
    download "$url" "$work/archive.tar.gz" "$expected"
    mkdir "$work/extracted"
    tar -xzf "$work/archive.tar.gz" -C "$work/extracted" "$member"
    mv "$work/extracted/$member" "$work/$name"
  fi
  chmod +x "$work/$name"
  mv "$work/$name" "$binary"
  rm -rf "$work"
  echo "$version $expected $(sha256_of "$binary")" >"$marker"
}

# The pinned checksum of a tool's download for this platform.
checksum() {
  case "$1-$os-$arch" in
    kind-linux-amd64) echo "$kind_sha256_linux_amd64" ;;
    kind-linux-arm64) echo "$kind_sha256_linux_arm64" ;;
    kind-darwin-amd64) echo "$kind_sha256_darwin_amd64" ;;
    kind-darwin-arm64) echo "$kind_sha256_darwin_arm64" ;;
    helm-linux-amd64) echo "$helm_sha256_linux_amd64" ;;
    helm-linux-arm64) echo "$helm_sha256_linux_arm64" ;;
    helm-darwin-amd64) echo "$helm_sha256_darwin_amd64" ;;
    helm-darwin-arm64) echo "$helm_sha256_darwin_arm64" ;;
    kubectl-linux-amd64) echo "$kubectl_sha256_linux_amd64" ;;
    kubectl-linux-arm64) echo "$kubectl_sha256_linux_arm64" ;;
    kubectl-darwin-amd64) echo "$kubectl_sha256_darwin_amd64" ;;
    kubectl-darwin-arm64) echo "$kubectl_sha256_darwin_arm64" ;;
    kubeconform-linux-amd64) echo "$kubeconform_sha256_linux_amd64" ;;
    kubeconform-linux-arm64) echo "$kubeconform_sha256_linux_arm64" ;;
    kubeconform-darwin-amd64) echo "$kubeconform_sha256_darwin_amd64" ;;
    kubeconform-darwin-arm64) echo "$kubeconform_sha256_darwin_arm64" ;;
  esac
}

install_tool kind "$kind_version" "$(checksum kind)" \
  "https://github.com/kubernetes-sigs/kind/releases/download/v$kind_version/kind-$os-$arch"
install_tool helm "$helm_version" "$(checksum helm)" \
  "https://get.helm.sh/helm-v$helm_version-$os-$arch.tar.gz" "$os-$arch/helm"
install_tool kubectl "$kubectl_version" "$(checksum kubectl)" \
  "https://dl.k8s.io/release/v$kubectl_version/bin/$os/$arch/kubectl"
install_tool kubeconform "$kubeconform_version" "$(checksum kubeconform)" \
  "https://github.com/yannh/kubeconform/releases/download/v$kubeconform_version/kubeconform-$os-$arch.tar.gz" kubeconform

echo "$bin"
