#!/usr/bin/env bash
# Verifies the Archify diagrams in docs/diagrams (#101): the pinned Archify skill, every source, every render and the
# index in docs/diagrams/README.md. The diagrams workflow (.github/workflows/diagrams.yml) runs it; it runs locally
# the same way.
#
#   scripts/ci/install-archify.sh     # once: install the Archify skills pinned in skills-lock.json
#   scripts/ci/verify-diagrams.sh
#
# Checks, in order:
#   1. The installed archify and archify-pr skills match skills-lock.json (install-archify.sh --check); archify doctor.
#   2. For every source <area>/<name>.<type>.json (type: a native Archify diagram type):
#      validate (schema, layout and, with --repo-root ., every cited path and line range at the pinned commit, at the
#      source's meta.quality_profile), deliver into a scratch folder, check --require-provenance and the real-browser
#      gate browser-check --require-provenance on that delivery, and then a byte comparison of the committed
#      <name>.<type>.html with it. Rendering is deterministic for a given Archify version, so a difference means the
#      source changed without a regenerated render, or the render was edited by hand. The committed render has no
#      provenance sidecar of its own (*.delivery.json records absolute paths and is gitignored); byte identity with
#      the fresh, provenance-checked delivery is what proves it.
#   3. For every story brief <name>.<type>.story.json: story attach onto the fresh render must reproduce the
#      committed <name>.<type>.story.html byte for byte, and check must pass (attach writes no provenance sidecar).
#   4. Every other HTML file is a render without a source and fails, except Code Analysis reports
#      (<name>-diagnosis.html), which are generated from a working tree and cannot be regenerated from a source.
#   5. The index table in docs/diagrams/README.md ("## Index"): every local link resolves (sources, renders and the
#      exports in docs/images), and every source, render, story and diagnosis report has a row.
#
# Environment:
#   DIAGRAMS_DIR     Folder to verify (default: docs/diagrams). Its README.md holds the index. The negative tests
#                    (scripts/ci/verify-diagrams.test.sh) point it at a copy.
#   ARCHIFY_CHROME   Chrome or Chromium executable for the browser gate (default: Archify's search of the PATH and
#                    the usual install locations). Without a browser the gate fails; it is never skipped.
#
# Exit codes: 0 everything verified, 1 a check failed, 2 usage or missing tools.
set -euo pipefail

if [ "$#" -ne 0 ]; then
  echo "Usage: $0" >&2
  exit 2
fi

repo_root="$(cd "$(dirname "${BASH_SOURCE[0]}")/../.." && pwd)"
cd "$repo_root"

diagrams_dir="${DIAGRAMS_DIR:-docs/diagrams}"
diagrams_dir="${diagrams_dir%/}"
archify=".claude/skills/archify/bin/archify.mjs"
native_types="architecture|workflow|sequence|dataflow|lifecycle|erd|tree|class|timeline|waterfall"

# Receipts carry no update notice, and the run needs no network access beyond the install: the pin is skills-lock.json.
export ARCHIFY_UPDATE_CHECK_DISABLED=1

if [ ! -d "$diagrams_dir" ] || [ ! -f "$diagrams_dir/README.md" ]; then
  echo "error: $diagrams_dir/README.md not found" >&2
  exit 2
fi
if ! command -v node > /dev/null 2>&1; then
  echo "error: Node.js 18+ is required" >&2
  exit 2
fi

failures=0
# fail <file> <message>: reports a failure (as an annotation in GitHub Actions) and keeps going.
fail() {
  failures=$((failures + 1))
  if [ "${GITHUB_ACTIONS:-}" = "true" ]; then
    echo "::error file=$1::$2"
  else
    echo "FAIL $1: $2" >&2
  fi
}

# Runs a command quietly; on failure prints the tail of its output.
run_quiet() {
  local log="$1"
  shift
  if "$@" > "$log" 2>&1; then
    return 0
  else
    local status=$?
    tail -n 40 "$log" >&2
    return "$status"
  fi
}

echo "== Archify skill (skills-lock.json)"
if ! scripts/ci/install-archify.sh --check; then
  echo "error: install the pinned Archify skills with scripts/ci/install-archify.sh" >&2
  exit 2
fi

echo "== archify doctor"
node "$archify" doctor

work="$(mktemp -d)"
trap 'rm -rf "$work"' EXIT

regenerate_hint() {
  echo "regenerate it with scripts/diagrams/render.sh $1"
}

sources=()
while IFS= read -r file; do
  sources+=("$file")
done < <(find "$diagrams_dir" -type f -name '*.json' | LC_ALL=C sort)

renders=()
for source in "${sources[@]+"${sources[@]}"}"; do
  name="$(basename "$source")"
  if [[ "$name" =~ ^(.+)\.(${native_types})\.json$ ]]; then
    type="${BASH_REMATCH[2]}"
  else
    continue
  fi
  render="${source%.json}.html"
  relative="${source#"$diagrams_dir"/}"
  fresh="$work/render/${relative%.json}.html"
  mkdir -p "$(dirname "$fresh")"
  log="$work/log.txt"
  echo "== $source ($type)"
  failures_before=$failures

  quality="$(node -e '
    const spec = JSON.parse(require("fs").readFileSync(process.argv[1], "utf8"));
    process.stdout.write(spec?.meta?.quality_profile ?? "showcase");
  ' "$source" 2> /dev/null)" || {
    fail "$source" "not valid JSON"
    continue
  }

  if ! run_quiet "$log" node "$archify" validate "$type" "$source" --quality "$quality" --repo-root .; then
    fail "$source" "archify validate failed (quality $quality, --repo-root .)"
    continue
  fi
  if ! run_quiet "$log" node "$archify" deliver "$type" "$source" "$fresh" --quality "$quality" --repo-root . --json; then
    fail "$source" "archify deliver failed"
    continue
  fi
  if ! run_quiet "$log" node "$archify" check "$fresh" --require-provenance; then
    fail "$source" "archify check --require-provenance failed on the delivered render"
  fi
  set +e
  run_quiet "$log" node "$archify" browser-check "$fresh" --require-provenance --summary --out-dir "$work/browser/${relative%.json}"
  browser_status=$?
  set -e
  if [ "$browser_status" -eq 2 ]; then
    fail "$source" "the browser gate was skipped: no Chrome or Chromium found (set ARCHIFY_CHROME)"
  elif [ "$browser_status" -ne 0 ]; then
    fail "$source" "archify browser-check --require-provenance failed"
  fi

  if [ "$failures" -eq "$failures_before" ]; then
    echo "   passed: validate, deliver, check --require-provenance, browser-check --require-provenance"
  fi
  if [ ! -f "$render" ]; then
    fail "$source" "render $render is missing; $(regenerate_hint "$source")"
  elif ! cmp -s "$fresh" "$render"; then
    fail "$render" "stale render: it is not the Archify render of $source; $(regenerate_hint "$source")"
  else
    echo "   render is current: $render"
  fi
  renders+=("$render")

  brief="${source%.json}.story.json"
  if [ -f "$brief" ]; then
    story="${source%.json}.story.html"
    fresh_story="$work/render/${relative%.json}.story.html"
    # The story links its brief by a path relative to itself, so attach a copy that sits next to the fresh render,
    # as the brief sits next to the committed one.
    fresh_brief="$work/render/${relative%.json}.story.json"
    cp "$brief" "$fresh_brief"
    if ! run_quiet "$log" node "$archify" story attach "$fresh" "$fresh_brief" "$fresh_story" --repo-root . --json; then
      fail "$brief" "archify story attach failed"
    elif ! run_quiet "$log" node "$archify" check "$fresh_story"; then
      fail "$story" "archify check failed on the attached story"
    elif [ ! -f "$story" ]; then
      fail "$brief" "story render $story is missing; $(regenerate_hint "$source")"
    elif ! cmp -s "$fresh_story" "$story"; then
      fail "$story" "stale story: it is not story attach of $brief onto $render; $(regenerate_hint "$source")"
    else
      echo "   story is current: $story"
    fi
    renders+=("$story")
  fi
done

# Story briefs without a native source.
while IFS= read -r brief; do
  native="${brief%.story.json}.json"
  if [ ! -f "$native" ] || ! [[ "$(basename "$native")" =~ \.(${native_types})\.json$ ]]; then
    fail "$brief" "story brief without a native source <name>.<type>.json next to it"
  fi
done < <(find "$diagrams_dir" -type f -name '*.story.json' | LC_ALL=C sort)

# HTML files that no source produces.
echo "== Renders without a source"
while IFS= read -r html; do
  case "$html" in
    *-diagnosis.html) continue ;;
  esac
  known=false
  for render in "${renders[@]+"${renders[@]}"}"; do
    if [ "$render" = "$html" ]; then
      known=true
      break
    fi
  done
  if [ "$known" = false ]; then
    fail "$html" "render without a source: add its <name>.<type>.json next to it, or delete it"
  fi
done < <(find "$diagrams_dir" -type f -name '*.html' ! -name '*.visual-check.html' | LC_ALL=C sort)

echo "== Index ($diagrams_dir/README.md)"
index_report="$work/index.txt"
if ! node - "$diagrams_dir" "$native_types" > "$index_report" << 'EOF'; then
const fs = require('fs');
const path = require('path');
const [dir, nativeTypes] = process.argv.slice(2);
const readme = fs.readFileSync(path.join(dir, 'README.md'), 'utf8');
const lines = readme.split('\n');
const start = lines.findIndex((line) => /^## Index\s*$/.test(line));
if (start < 0) {
  console.log(`${dir}/README.md\thas no "## Index" section`);
  process.exit(1);
}
let end = lines.findIndex((line, i) => i > start && /^## /.test(line));
if (end < 0) end = lines.length;
// The data rows of the index tables: table lines without the |---| separators and the header row above each.
const section = lines.slice(start + 1, end);
const isSeparator = (line) => /^\|(\s*:?-+:?\s*\|)+\s*$/.test(line);
const rows = section.filter((line, i) => line.startsWith('|') && !isSeparator(line) && !isSeparator(section[i + 1] ?? ''));
const linked = new Set();
let problems = 0;
for (const row of rows) {
  for (const match of row.matchAll(/\]\(([^)\s]+)\)/g)) {
    const target = match[1].split('#')[0];
    if (!target || /^[a-z][a-z0-9+.-]*:/i.test(target)) continue;
    const resolved = path.normalize(path.join(dir, decodeURI(target)));
    linked.add(resolved);
    if (!fs.existsSync(resolved)) {
      console.log(`${dir}/README.md\tthe index links ${target}, which does not exist (${resolved})`);
      problems++;
    }
  }
}
const required = [];
const walk = (folder) => {
  for (const entry of fs.readdirSync(folder, { withFileTypes: true })) {
    const full = path.join(folder, entry.name);
    if (entry.isDirectory()) walk(full);
    else if (new RegExp(`\\.(${nativeTypes})(\\.story)?\\.(json|html)$`).test(entry.name) || entry.name.endsWith('-diagnosis.html')) {
      required.push(path.normalize(full));
    }
  }
};
walk(dir);
for (const file of required.sort()) {
  if (!linked.has(file)) {
    console.log(`${file}\thas no link in the index table of ${dir}/README.md`);
    problems++;
  }
}
console.log(`#\t${rows.length} index rows, ${linked.size} local links, ${required.length} files that need a row`);
process.exit(problems > 0 ? 1 : 0);
EOF
  index_ok=false
else
  index_ok=true
fi
index_problems=0
while IFS=$'\t' read -r file message; do
  if [ "$file" = "#" ]; then
    echo "   $message"
  else
    index_problems=$((index_problems + 1))
    fail "$file" "$message"
  fi
done < "$index_report"
if [ "$index_ok" = false ] && [ "$index_problems" -eq 0 ]; then
  fail "$diagrams_dir/README.md" "the index check failed"
fi

if [ "$failures" -gt 0 ]; then
  echo "Diagrams: $failures problem(s). See docs/diagrams/README.md, \"Add a diagram\"." >&2
  exit 1
fi
echo "Diagrams: all sources, renders and index links verified."
