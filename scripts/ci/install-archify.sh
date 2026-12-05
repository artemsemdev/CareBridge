#!/usr/bin/env bash
# Installs the Archify skills (archify, archify-pr) into .claude/skills/ (gitignored) from immutable GitHub sources and
# verifies them against skills-lock.json (#101). Used by the diagrams CI job and by anyone who authors diagrams locally.
#
#   scripts/ci/install-archify.sh           # install, or keep an existing install whose content hash matches the lock
#   scripts/ci/install-archify.sh --check   # verify the existing install only; download nothing
#
# Sources, pinned below:
#   archify      the archify.zip asset of the GitHub release (https://github.com/tt-a1i/archify/releases), verified
#                against its pinned sha256 before it is unpacked.
#   archify-pr   has no release asset: its folder in the Archify repository at the release's commit, fetched by
#                commit SHA (a sparse, blob-filtered git fetch of that one folder).
# Then each unpacked folder must match the `computedHash` that skills-lock.json records for it: the content hash the
# `skills` CLI computes (scripts/ci/skill-folder-hash.mjs). That hash is also what --check verifies.
#
# archify.si's .well-known download (what `npx skills add https://archify.si` uses, and the `wellKnownDigest` in
# skills-lock.json) is not used: it serves only its current archives, and it repackaged 3.3.4 after its release.
#
# Upgrading Archify is a deliberate change (docs/diagrams/README.md, "Upgrade Archify"): set the version, commit and
# sha256 below, update the two computedHash values in skills-lock.json, and regenerate every diagram in the same pull
# request.
#
# Requirements: Node.js 18+, curl, unzip, git 2.35+ (sparse-checkout --no-cone), sha256sum or shasum.
# Exit codes: 0 installed and verified, 1 download or verification failed, 2 usage or missing tools.
set -euo pipefail

# Pinned Archify release (https://github.com/tt-a1i/archify/releases/tag/v3.3.4).
archify_version="3.3.4"
archify_repository="https://github.com/tt-a1i/archify"
# The commit that the v3.3.4 tag points to (gh api repos/tt-a1i/archify/commits/v3.3.4 --jq .sha).
archify_commit="0bca221f87be336615c56f1e93dcb16a038e5ec7"
# sha256 of the release's archify.zip asset (the "digest" in gh release view v3.3.4 --repo tt-a1i/archify --json assets).
archify_zip_sha256="5fe3dc8ea44ba520fb85bdd7ab7f0ceff6ee8c8957eef91d6540dc947d8c5f99"

usage() {
  echo "Usage: $0 [--check]" >&2
  exit 2
}

check_only=false
case "${1:-}" in
  "") ;;
  --check) check_only=true ;;
  *) usage ;;
esac

repo_root="$(cd "$(dirname "${BASH_SOURCE[0]}")/../.." && pwd)"
cd "$repo_root"

required_tools=(node)
if [ "$check_only" = false ]; then
  required_tools+=(curl unzip git)
fi
for tool in "${required_tools[@]}"; do
  if ! command -v "$tool" > /dev/null 2>&1; then
    echo "error: '$tool' is required" >&2
    exit 2
  fi
done
if command -v sha256sum > /dev/null 2>&1; then
  sha256() { sha256sum "$1" | cut -d ' ' -f 1; }
elif command -v shasum > /dev/null 2>&1; then
  sha256() { shasum -a 256 "$1" | cut -d ' ' -f 1; }
else
  echo "error: sha256sum or shasum is required" >&2
  exit 2
fi

skills_dir=".claude/skills"
skills=(archify archify-pr)

# The computedHash that skills-lock.json records for a skill.
locked_hash() {
  node -e '
    const lock = JSON.parse(require("fs").readFileSync("skills-lock.json", "utf8"));
    const value = lock.skills?.[process.argv[1]]?.computedHash;
    if (typeof value !== "string" || !/^[0-9a-f]{64}$/.test(value)) process.exit(1);
    process.stdout.write(value);
  ' "$1" || {
    echo "error: skills-lock.json has no computedHash for the '$1' skill" >&2
    exit 1
  }
}

installed_hash() {
  if [ -f "$skills_dir/$1/SKILL.md" ]; then
    node scripts/ci/skill-folder-hash.mjs "$skills_dir/$1"
  fi
}

work="$(mktemp -d)"
trap 'rm -rf "$work"' EXIT

# fetch_archify: the release asset, verified and unpacked into $work/archify. (The fetch functions run in the main
# shell, not in a command substitution, so that set -e stops them at the first failing command.)
fetch_archify() {
  local archive="$work/archify.zip" url="$archify_repository/releases/download/v$archify_version/archify.zip"
  echo "archify: downloading $url"
  curl --fail --silent --show-error --location --proto '=https' --tlsv1.2 --retry 3 --max-time 300 \
    --output "$archive" "$url"
  local actual
  actual="$(sha256 "$archive")"
  if [ "$actual" != "$archify_zip_sha256" ]; then
    echo "error: archify.zip sha256 $actual does not match the pinned $archify_zip_sha256" >&2
    exit 1
  fi
  unzip -q "$archive" -d "$work/archify-zip"
  if [ ! -f "$work/archify-zip/archify/SKILL.md" ]; then
    echo "error: archify.zip has no archify/SKILL.md" >&2
    exit 1
  fi
  mv "$work/archify-zip/archify" "$work/archify"
}

# fetch_archify_pr: the archify-pr folder of the Archify repository at the pinned commit, into $work/archify-pr.
fetch_archify_pr() {
  local clone="$work/archify-repo"
  echo "archify-pr: fetching archify-pr/ at $archify_repository/tree/$archify_commit"
  # No user or system git configuration (URL rewrites, credential helpers): an anonymous fetch of a public repository.
  local git=(env GIT_CONFIG_GLOBAL=/dev/null GIT_CONFIG_NOSYSTEM=1 GIT_TERMINAL_PROMPT=0 git)
  "${git[@]}" -c init.defaultBranch=main init --quiet "$clone"
  "${git[@]}" -C "$clone" remote add origin "$archify_repository.git"
  "${git[@]}" -C "$clone" sparse-checkout set --no-cone archify-pr/
  "${git[@]}" -C "$clone" fetch --quiet --depth 1 --filter=blob:none origin "$archify_commit"
  "${git[@]}" -C "$clone" -c advice.detachedHead=false checkout --quiet FETCH_HEAD
  local fetched
  fetched="$("${git[@]}" -C "$clone" rev-parse HEAD)"
  if [ "$fetched" != "$archify_commit" ]; then
    echo "error: fetched commit $fetched, expected $archify_commit" >&2
    exit 1
  fi
  if [ ! -f "$clone/archify-pr/SKILL.md" ]; then
    echo "error: the Archify repository has no archify-pr/SKILL.md at $archify_commit" >&2
    exit 1
  fi
  mv "$clone/archify-pr" "$work/archify-pr"
}

status=0
for skill in "${skills[@]}"; do
  expected_hash="$(locked_hash "$skill")"
  actual_hash="$(installed_hash "$skill")"
  if [ "$actual_hash" = "$expected_hash" ]; then
    echo "$skill: installed, matches skills-lock.json ($expected_hash)"
    continue
  fi
  if [ "$check_only" = true ]; then
    if [ -z "$actual_hash" ]; then
      echo "error: $skill is not installed in $skills_dir/$skill; run $0" >&2
    else
      echo "error: $skill in $skills_dir/$skill does not match skills-lock.json (computedHash $actual_hash, expected $expected_hash); run $0" >&2
    fi
    status=1
    continue
  fi

  case "$skill" in
    archify) fetch_archify ;;
    archify-pr) fetch_archify_pr ;;
  esac
  unpacked="$work/$skill"
  unpacked_hash="$(node scripts/ci/skill-folder-hash.mjs "$unpacked")"
  if [ "$unpacked_hash" != "$expected_hash" ]; then
    echo "error: $skill from Archify $archify_version has computedHash $unpacked_hash, but skills-lock.json records $expected_hash" >&2
    exit 1
  fi

  mkdir -p "$skills_dir"
  rm -rf "${skills_dir:?}/$skill"
  mv "$unpacked" "$skills_dir/$skill"
  echo "$skill: installed and verified (Archify $archify_version, computedHash $expected_hash)"
done

if [ "$status" -ne 0 ]; then
  exit "$status"
fi
version="$(node -p 'require("./.claude/skills/archify/package.json").version')"
if [ "$version" != "$archify_version" ]; then
  echo "error: the installed archify is version $version, the script pins $archify_version" >&2
  exit 1
fi
echo "Archify $version is installed in $skills_dir/archify (CLI: node $skills_dir/archify/bin/archify.mjs)"
