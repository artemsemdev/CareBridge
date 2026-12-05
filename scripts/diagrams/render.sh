#!/usr/bin/env bash
# Renders Archify diagram sources into their committed HTML (#101): `archify finalize` (validate, deliver, strict
# provenance check, real-browser check) with --repo-root . and the source's meta.quality_profile, then, when a story
# brief <name>.<type>.story.json sits next to the source, `archify story attach` into <name>.<type>.story.html.
#
#   scripts/diagrams/render.sh docs/diagrams/<area>/<name>.<type>.json [...]
#   scripts/diagrams/render.sh --all     # every source in docs/diagrams (after an Archify upgrade)
#
# Each run writes its browser evidence and receipts to a new .archify/review/<name>.<type>-<timestamp>/ folder
# (gitignored): Archify refuses to reuse a review folder for a changed render. The render is written next to the
# source; its *.delivery.json provenance sidecar is gitignored. scripts/ci/verify-diagrams.sh checks the result.
#
# Needs the pinned Archify skill (scripts/ci/install-archify.sh), Node.js 18+ and Chrome or Chromium.
# Exit codes: 0 every source rendered, 1 a gate failed (see the printed receipt), 2 usage or missing tools.
set -euo pipefail

if [ "$#" -eq 0 ]; then
  echo "Usage: $0 docs/diagrams/<area>/<name>.<type>.json [...] | --all" >&2
  exit 2
fi

repo_root="$(cd "$(dirname "${BASH_SOURCE[0]}")/../.." && pwd)"
archify=".claude/skills/archify/bin/archify.mjs"
native_types="architecture|workflow|sequence|dataflow|lifecycle|erd|tree|class|timeline|waterfall"
export ARCHIFY_UPDATE_CHECK_DISABLED=1

arguments=("$@")
if [ "$*" = "--all" ]; then
  arguments=()
  while IFS= read -r file; do
    if [[ "$(basename "$file")" =~ \.(${native_types})\.json$ ]]; then
      arguments+=("$file")
    fi
  done < <(find "$repo_root/docs/diagrams" -type f -name '*.json' | LC_ALL=C sort)
fi

sources=()
for argument in "${arguments[@]+"${arguments[@]}"}"; do
  if [ ! -f "$argument" ]; then
    echo "error: $argument does not exist" >&2
    exit 2
  fi
  sources+=("$(cd "$(dirname "$argument")" && pwd)/$(basename "$argument")")
done

cd "$repo_root"
if [ ! -f "$archify" ]; then
  echo "error: the Archify skill is not installed; run scripts/ci/install-archify.sh" >&2
  exit 2
fi

status=0
for absolute in "${sources[@]+"${sources[@]}"}"; do
  source="${absolute#"$repo_root"/}"
  name="$(basename "$source")"
  if ! [[ "$name" =~ ^(.+)\.(${native_types})\.json$ ]]; then
    echo "error: $source is not named <name>.<type>.json with a native Archify type ($native_types)" >&2
    exit 2
  fi
  type="${BASH_REMATCH[2]}"
  render="${source%.json}.html"
  quality="$(node -e '
    const spec = JSON.parse(require("fs").readFileSync(process.argv[1], "utf8"));
    process.stdout.write(spec?.meta?.quality_profile ?? "showcase");
  ' "$source")"
  review=".archify/review/${name%.json}-$(date +%Y%m%d-%H%M%S)"
  mkdir -p "$review"
  echo "== $source -> $render ($type, quality $quality)"
  if node "$archify" finalize "$type" "$source" "$render" --repo-root . --quality "$quality" --out-dir "$review" --json \
    > "$review/finalize.stdout.json"; then
    echo "   finalize passed (receipts: $review)"
  else
    echo "   finalize FAILED: read $review/finalize.stdout.json and the repair guidance in .claude/skills/archify/references/delivery-contract.md" >&2
    status=1
    continue
  fi

  brief="${source%.json}.story.json"
  if [ -f "$brief" ]; then
    story="${source%.json}.story.html"
    if node "$archify" story attach "$render" "$brief" "$story" --repo-root . --json > "$review/story.stdout.json"; then
      echo "   story attached: $story"
    else
      echo "   story attach FAILED: read $review/story.stdout.json" >&2
      status=1
    fi
  fi
done
exit "$status"
