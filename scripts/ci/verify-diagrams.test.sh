#!/usr/bin/env bash
# Negative tests for scripts/ci/verify-diagrams.sh (#101): each case copies docs/diagrams and docs/images into a
# scratch folder, breaks one thing, and expects the verification to fail with the matching message. The first case,
# an unchanged copy, must pass, so that every later failure comes from its own change. The story cases attach a
# story to the copy of the legacy diagram: done as documented it passes, and an edited brief fails.
#
#   scripts/ci/verify-diagrams.test.sh
#
# Needs what verify-diagrams.sh needs (the pinned Archify skill, Node.js, Chrome or Chromium).
set -euo pipefail

repo_root="$(cd "$(dirname "${BASH_SOURCE[0]}")/../.." && pwd)"
cd "$repo_root"

source_json="legacy/v0.6-architecture.architecture.json"
render_html="legacy/v0.6-architecture.architecture.html"
dark_export="legacy/v0.6-architecture-dark.png"

work="$(mktemp -d)"
trap 'rm -rf "$work"' EXIT

passed=0
failed=0

# fixture: a fresh copy of the legacy diagrams and their exports, laid out like the repository (docs/diagrams,
# docs/images), with an index that keeps only the rows linking legacy files. Every case changes the legacy diagram,
# so the other areas are left out: they would only slow each case down and tie it to files outside the copy.
fixture() {
  rm -rf "$work/docs"
  mkdir -p "$work/docs/diagrams" "$work/docs/images"
  cp -R docs/diagrams/legacy "$work/docs/diagrams/legacy"
  [ -f docs/diagrams/.gitignore ] && cp docs/diagrams/.gitignore "$work/docs/diagrams/.gitignore"
  cp -R docs/images/legacy "$work/docs/images/legacy"
  python3 -I -c '
import re, sys
link = re.compile(r"\]\(([^)#\s]+)")
for line in open(sys.argv[1], encoding="utf-8"):
    targets = link.findall(line) if line.lstrip().startswith("|") else []
    if any("legacy/" not in t and not t.startswith(("http://", "https://")) for t in targets):
        continue
    sys.stdout.write(line)
' docs/diagrams/README.md > "$work/docs/diagrams/README.md"
}

# expect <name> <0|1> [<text the output must contain>]
expect() {
  local name="$1" expected_status="$2" expected_text="${3:-}" status
  set +e
  DIAGRAMS_DIR="$work/docs/diagrams" scripts/ci/verify-diagrams.sh > "$work/out.txt" 2>&1
  status=$?
  set -e
  if [ "$status" -ne "$expected_status" ]; then
    echo "not ok - $name: exit $status, expected $expected_status" >&2
    tail -n 30 "$work/out.txt" >&2
    failed=$((failed + 1))
  elif [ -n "$expected_text" ] && ! grep -qF -- "$expected_text" "$work/out.txt"; then
    echo "not ok - $name: the output does not contain \"$expected_text\"" >&2
    tail -n 30 "$work/out.txt" >&2
    failed=$((failed + 1))
  else
    echo "ok - $name"
    passed=$((passed + 1))
  fi
}

fixture
expect "an unchanged copy passes" 0 "render is current"

# The source changes (a new title) but the committed render is the old one.
fixture
node -e '
  const fs = require("fs");
  const file = process.argv[1];
  const spec = JSON.parse(fs.readFileSync(file, "utf8"));
  spec.meta.title += " (edited)";
  fs.writeFileSync(file, JSON.stringify(spec, null, 2) + "\n");
' "$work/docs/diagrams/$source_json"
expect "a source changed without a regenerated render fails" 1 "stale render"

fixture
printf '<!-- edited by hand -->\n' >> "$work/docs/diagrams/$render_html"
expect "a render edited by hand fails" 1 "stale render"

fixture
rm "$work/docs/diagrams/$render_html"
expect "a source without its render fails" 1 "is missing"

fixture
cp "$work/docs/diagrams/$render_html" "$work/docs/diagrams/legacy/orphan.architecture.html"
expect "a render without a source fails" 1 "render without a source"

fixture
rm "$work/docs/images/$dark_export"
expect "an export linked from the index that is missing fails" 1 "which does not exist"

fixture
grep -vF "($source_json)" "$work/docs/diagrams/README.md" > "$work/readme.md"
mv "$work/readme.md" "$work/docs/diagrams/README.md"
expect "a source without an index row fails" 1 "has no link in the index table"

# Story briefs: a brief attached as documented and linked from the index passes; a brief edited without attaching
# it again fails.
archify=".claude/skills/archify/bin/archify.mjs"
story_brief="${source_json%.json}.story.json"
story_html="${source_json%.json}.story.html"
add_story() {
  fixture
  local dir="$work/docs/diagrams"
  ARCHIFY_UPDATE_CHECK_DISABLED=1 node "$archify" story draft "$dir/$render_html" "$dir/$story_brief" --json > /dev/null
  rm -f "$dir/${story_brief%.json}.source.json"
  node -e '
    const fs = require("fs");
    const file = process.argv[1];
    const brief = JSON.parse(fs.readFileSync(file, "utf8"));
    brief.intro = "The v0.6 system before the rewrite.";
    brief.outro = "Each part was replaced in v2.";
    brief.scenes = [{
      title: "Entry path",
      points: brief.scenes[0].points.slice(0, 2).map((point) => ({
        ...point, text: "What " + point.title + " did.", caption: point.title + " handles the request.",
      })),
    }];
    fs.writeFileSync(file, JSON.stringify(brief, null, 2) + "\n");
  ' "$dir/$story_brief"
  ARCHIFY_UPDATE_CHECK_DISABLED=1 node "$archify" story attach "$dir/$render_html" "$dir/$story_brief" "$dir/$story_html" \
    --repo-root . --json > /dev/null
  node -e '
    const fs = require("fs");
    const [file, brief, html] = process.argv.slice(1);
    const source = brief.replace(/\.story\.json$/, ".json");
    const render = html.replace(/\.story\.html$/, ".html");
    let readme = fs.readFileSync(file, "utf8");
    readme = readme.replace("[json](" + source + ")", "[json](" + source + "), [story](" + brief + ")")
      .replace("[html](" + render + ")", "[html](" + render + "), [story](" + html + ")");
    fs.writeFileSync(file, readme);
  ' "$dir/README.md" "$story_brief" "$story_html"
}

add_story
expect "an attached story with its index links passes" 0 "story is current"

add_story
node -e '
  const fs = require("fs");
  const file = process.argv[1];
  const brief = JSON.parse(fs.readFileSync(file, "utf8"));
  brief.outro = "Edited without attaching the story again.";
  fs.writeFileSync(file, JSON.stringify(brief, null, 2) + "\n");
' "$work/docs/diagrams/$story_brief"
expect "a story brief changed without a regenerated story fails" 1 "stale story"

echo "$passed passed, $failed failed"
[ "$failed" -eq 0 ]
