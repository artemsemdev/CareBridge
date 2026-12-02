#!/bin/sh
# Checks that a commit message follows Conventional Commits, as described in CONTRIBUTING.md
# ("Conventional Commits"). Runs as the lefthook commit-msg hook; dependency-free POSIX sh, so it works
# on macOS, Linux, the dev container and Git for Windows without a Node.js toolchain.
#
# Usage: scripts/check-commit-msg.sh <path-to-commit-message-file>
#
# Accepted header: <type>(<optional scope>)<optional !>: <subject>
#   type    feat | fix | docs | style | test | refactor | perf | build | ci | chore | revert
#   scope   lowercase letters, digits, '.', '_', '/' or '-' (e.g. care-management, adr, bff)
#   subject at least one character, no trailing period; the whole header is at most 100 characters
# Passed through unchecked: merge commits ("Merge ..."), git revert commits ('Revert "..."'), and
# fixup!/squash!/amend! commits that `git rebase --autosquash` folds into a checked commit.

set -eu

types='feat|fix|docs|style|test|refactor|perf|build|ci|chore|revert'
max_header_length=100

if [ "$#" -ne 1 ] || [ ! -f "$1" ]; then
  echo "usage: $0 <commit-message-file>" >&2
  exit 2
fi

# The header is the first line that is neither empty nor a git comment.
header=$(grep -v '^#' "$1" | sed -e 's/[[:space:]]*$//' | grep -v '^$' | head -n 1 || true)

if [ -z "$header" ]; then
  echo "commit-msg: the commit message is empty." >&2
  exit 1
fi

case "$header" in
  'Merge '* | 'Revert "'* | 'fixup! '* | 'squash! '* | 'amend! '*)
    exit 0
    ;;
esac

fail() {
  {
    echo "commit-msg: $1"
    echo ""
    echo "  got:      $header"
    echo "  expected: <type>(<optional scope>)<optional !>: <subject>"
    echo "  types:    $(echo "$types" | sed 's/|/, /g')"
    echo "  example:  feat(care-management): add discharge milestone to care plans"
    echo ""
    echo "See CONTRIBUTING.md -> \"Conventional Commits\"."
  } >&2
  exit 1
}

if ! printf '%s\n' "$header" | grep -Eq "^($types)(\([a-z0-9][a-z0-9._/-]*\))?!?: [^[:space:]]"; then
  fail "the header does not follow Conventional Commits."
fi

case "$header" in
  *.)
    fail "the subject must not end with a period."
    ;;
esac

header_length=$(printf '%s' "$header" | wc -m | tr -d ' ')
if [ "$header_length" -gt "$max_header_length" ]; then
  fail "the header is $header_length characters long; keep it at $max_header_length or fewer."
fi

exit 0
