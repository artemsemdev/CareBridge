#!/usr/bin/env bash
# postCreateCommand of the CareBridge dev container: runs once, in the workspace folder, as the remote user.
set -euo pipefail

echo "==> pnpm (corepack)"
# Node.js 25 and later no longer bundle corepack, so install it from npm when it is missing. --force lets its
# yarn shim replace the yarn that the node feature installs (corepack then manages yarn as well).
if ! command -v corepack >/dev/null 2>&1; then
  npm install --global --force --no-audit --no-fund corepack
fi
corepack enable pnpm
pnpm --version

echo "==> git hooks (lefthook)"
# Codespaces and `devcontainer up` on a normal clone have a usable .git. A git worktree whose main
# repository is outside the container does not; install the hooks on the host in that case.
if git rev-parse --git-dir >/dev/null 2>&1; then
  lefthook install
else
  echo "Not a usable git repository inside the container; skipping 'lefthook install'."
fi

echo "==> .NET packages"
# Locked mode: the committed packages.lock.json files decide every package version and content hash (#172).
dotnet restore CareBridge.slnx --locked-mode

echo "==> v2 SPA packages (pnpm)"
# The exact versions in pnpm-lock.yaml. Run from the app folder, so corepack uses the pnpm version pinned in its
# package.json ("packageManager").
(cd src/Frontend && pnpm install --frozen-lockfile)

echo "==> legacy SPA packages (npm)"
npm ci --prefix src/web/carebridge-ui --no-audit --no-fund

echo "==> tool versions"
dotnet --version
aspire --version
node --version
npm --version
docker --version
gitleaks version
lefthook version

echo "Dev container ready. Run 'aspire run' from the repository root."
