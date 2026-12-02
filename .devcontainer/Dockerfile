# Base image of the CareBridge dev container. The .NET SDK, Node.js, Docker-in-Docker and the Aspire CLI come
# from dev container features (devcontainer.json); this file adds the git hook tools, pinned by version and
# SHA-256 so that a rebuild never picks up an unverified binary. Builds on linux/amd64 (Codespaces) and
# linux/arm64 (Apple Silicon).
# Pinned by digest (OpenSSF Scorecard, Pinned-Dependencies); Dependabot's docker ecosystem keeps the digest current.
FROM mcr.microsoft.com/devcontainers/base:3-ubuntu24.04@sha256:88171bb581e19bbb45db77a16a3a5475e2f9ddce025b044c2e5a69a6a1e24fa1

# gitleaks: pre-commit secret scan (lefthook.yml). https://github.com/gitleaks/gitleaks/releases
ARG GITLEAKS_VERSION=8.30.1
ARG GITLEAKS_SHA256_AMD64=551f6fc83ea457d62a0d98237cbad105af8d557003051f41f3e7ca7b3f2470eb
ARG GITLEAKS_SHA256_ARM64=e4a487ee7ccd7d3a7f7ec08657610aa3606637dab924210b3aee62570fb4b080

# lefthook: git hooks manager. https://github.com/evilmartians/lefthook/releases
ARG LEFTHOOK_VERSION=2.2.4
ARG LEFTHOOK_SHA256_AMD64=77fd1a6b843dba7e6c609d53c9e38b61501045bf0a5244895a95b65dceb255ee
ARG LEFTHOOK_SHA256_ARM64=ef58fcd0c86ff402cb41b30db298d54856a23ecb516987857501c5b374b364dc

RUN set -eux; \
    arch="$(dpkg --print-architecture)"; \
    case "${arch}" in \
      amd64) gitleaks_arch=x64;   gitleaks_sha="${GITLEAKS_SHA256_AMD64}"; lefthook_arch=x86_64; lefthook_sha="${LEFTHOOK_SHA256_AMD64}" ;; \
      arm64) gitleaks_arch=arm64; gitleaks_sha="${GITLEAKS_SHA256_ARM64}"; lefthook_arch=arm64;  lefthook_sha="${LEFTHOOK_SHA256_ARM64}" ;; \
      *) echo "Unsupported architecture: ${arch}" >&2; exit 1 ;; \
    esac; \
    tmp="$(mktemp -d)"; \
    curl -fsSL -o "${tmp}/gitleaks.tar.gz" \
      "https://github.com/gitleaks/gitleaks/releases/download/v${GITLEAKS_VERSION}/gitleaks_${GITLEAKS_VERSION}_linux_${gitleaks_arch}.tar.gz"; \
    echo "${gitleaks_sha}  ${tmp}/gitleaks.tar.gz" | sha256sum -c -; \
    tar -xzf "${tmp}/gitleaks.tar.gz" -C "${tmp}" gitleaks; \
    install -m 0755 "${tmp}/gitleaks" /usr/local/bin/gitleaks; \
    curl -fsSL -o "${tmp}/lefthook" \
      "https://github.com/evilmartians/lefthook/releases/download/v${LEFTHOOK_VERSION}/lefthook_${LEFTHOOK_VERSION}_Linux_${lefthook_arch}"; \
    echo "${lefthook_sha}  ${tmp}/lefthook" | sha256sum -c -; \
    install -m 0755 "${tmp}/lefthook" /usr/local/bin/lefthook; \
    rm -rf "${tmp}"; \
    gitleaks version; \
    lefthook version
