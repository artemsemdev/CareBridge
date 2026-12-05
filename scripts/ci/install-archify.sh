#!/usr/bin/env bash
# Installs the Archify skills (archify, archify-pr) pinned in skills-lock.json into .claude/skills/ (gitignored) and
# verifies them (#101). Used by the diagrams CI job and by anyone who authors diagrams locally.
#
#   scripts/ci/install-archify.sh           # install, or keep an existing install whose content hash matches the lock
#   scripts/ci/install-archify.sh --check   # verify the existing install only; download nothing
#
# skills-lock.json pins each skill twice:
#   wellKnownDigest  sha256 of the archive that archify.si publishes. The archive is content-addressed
#                    (<sourceUrl>/.well-known/agent-skills/<skill>.<sha256>.zip), so a pinned archive stays
#                    downloadable after newer releases; the script verifies the download against this digest.
#   computedHash     hash of the unpacked skill folder, as the `skills` CLI computes it
#                    (scripts/ci/skill-folder-hash.mjs). Checked after unpacking and on every --check.
#
# Upgrading Archify is a deliberate change: install the new release with the `skills` CLI (docs/diagrams/README.md,
# "Upgrade Archify"), commit the rewritten skills-lock.json, and regenerate every diagram in the same pull request.
#
# Requirements: Node.js 18+, curl, unzip, sha256sum or shasum.
# Exit codes: 0 installed and verified, 1 download or verification failed, 2 usage or missing tools.
set -euo pipefail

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

for tool in node curl unzip; do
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

# Reads one field of a skill's entry in skills-lock.json.
lock_field() {
  node -e '
    const lock = JSON.parse(require("fs").readFileSync("skills-lock.json", "utf8"));
    const value = lock.skills?.[process.argv[1]]?.[process.argv[2]];
    if (typeof value !== "string" || value === "") process.exit(1);
    process.stdout.write(value);
  ' "$1" "$2" || {
    echo "error: skills-lock.json has no '$2' for the '$1' skill" >&2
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

status=0
for skill in "${skills[@]}"; do
  expected_hash="$(lock_field "$skill" computedHash)"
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

  source_url="$(lock_field "$skill" sourceUrl)"
  digest="$(lock_field "$skill" wellKnownDigest)"
  digest_hex="${digest#sha256:}"
  if [ "$digest_hex" = "$digest" ] || ! [[ "$digest_hex" =~ ^[0-9a-f]{64}$ ]]; then
    echo "error: the wellKnownDigest of $skill is not a sha256 digest: $digest" >&2
    exit 1
  fi
  archive_url="${source_url%/}/.well-known/agent-skills/$skill.$digest_hex.zip"
  archive="$work/$skill.zip"
  echo "$skill: downloading $archive_url"
  curl --fail --silent --show-error --location --proto '=https' --tlsv1.2 --retry 3 --max-time 120 \
    --output "$archive" "$archive_url"

  archive_hash="$(sha256 "$archive")"
  if [ "$archive_hash" != "$digest_hex" ]; then
    echo "error: $skill archive sha256 $archive_hash does not match the wellKnownDigest $digest_hex in skills-lock.json" >&2
    exit 1
  fi

  unpacked="$work/$skill"
  unzip -q "$archive" -d "$unpacked"
  unpacked_hash="$(node scripts/ci/skill-folder-hash.mjs "$unpacked")"
  if [ "$unpacked_hash" != "$expected_hash" ]; then
    echo "error: unpacked $skill computedHash $unpacked_hash does not match skills-lock.json ($expected_hash)" >&2
    exit 1
  fi

  mkdir -p "$skills_dir"
  rm -rf "${skills_dir:?}/$skill"
  mv "$unpacked" "$skills_dir/$skill"
  echo "$skill: installed and verified (archive sha256 $digest_hex, computedHash $expected_hash)"
done

if [ "$status" -ne 0 ]; then
  exit "$status"
fi
version="$(node -p 'require("./.claude/skills/archify/package.json").version')"
echo "Archify $version is installed in $skills_dir/archify (CLI: node $skills_dir/archify/bin/archify.mjs)"
