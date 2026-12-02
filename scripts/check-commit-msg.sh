#!/bin/sh
# Checks that a commit message follows Conventional Commits, as described in CONTRIBUTING.md
# ("Conventional Commits"). Runs as the lefthook commit-msg hook; dependency-free POSIX sh, so it works
# on macOS, Linux, the dev container and Git for Windows without a Node.js toolchain.
#
# Usage: scripts/check-commit-msg.sh [--pr-title] <path-to-commit-message-file>
#
# Accepted header: <type>(<optional scope>)<optional !>: <subject>
#   type    feat | fix | security | docs | style | test | refactor | perf | build | ci | chore | revert
#   scope   lowercase letters, digits, '.', '_', '/' or '-' (e.g. care-management, adr, bff)
#   subject at least one character, no trailing period; the whole header is at most 100 characters
# Passed through unchecked: merge commits ("Merge ..."), git revert commits ('Revert "..."'), and
# fixup!/squash!/amend! commits that `git rebase --autosquash` folds into a checked commit.
#
# --pr-title checks a pull request title instead (the pr-title job in .github/workflows/release-checks.yml). The
# title becomes the squash commit subject on master, and GitHub appends " (#<number>)" to it, so the title may be at
# most 92 characters (100 minus " (#1234)"), and nothing is passed through unchecked: the subject feeds the
# changelog (docs/developer/releasing.md).

set -eu

types='feat|fix|security|docs|style|test|refactor|perf|build|ci|chore|revert'
max_header_length=100
label=commit-msg
what=header
pr_title=false

if [ "$#" -ge 1 ] && [ "$1" = "--pr-title" ]; then
  pr_title=true
  max_header_length=92
  label=pr-title
  what=title
  shift
fi

if [ "$#" -ne 1 ] || [ ! -f "$1" ]; then
  echo "usage: $0 [--pr-title] <commit-message-file>" >&2
  exit 2
fi

# The header is the first line that is neither empty nor a git comment.
header=$(grep -v '^#' "$1" | sed -e 's/[[:space:]]*$//' | grep -v '^$' | head -n 1 || true)
# A pull request title is one line, and a leading '#' is part of it.
if [ "$pr_title" = true ]; then
  header=$(head -n 1 "$1" | sed -e 's/[[:space:]]*$//')
fi

if [ -z "$header" ]; then
  echo "$label: the $what is empty." >&2
  exit 1
fi

if [ "$pr_title" = false ]; then
  case "$header" in
    'Merge '* | 'Revert "'* | 'fixup! '* | 'squash! '* | 'amend! '*)
      exit 0
      ;;
  esac
fi

fail() {
  {
    echo "$label: $1"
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
  fail "the $what does not follow Conventional Commits."
fi

case "$header" in
  *.)
    fail "the subject must not end with a period."
    ;;
esac

header_length=$(printf '%s' "$header" | wc -m | tr -d ' ')
if [ "$header_length" -gt "$max_header_length" ]; then
  if [ "$pr_title" = true ]; then
    fail "the title is $header_length characters long; keep it at $max_header_length or fewer, so that the squash commit subject with \" (#<number>)\" stays within 100."
  fi
  fail "the header is $header_length characters long; keep it at $max_header_length or fewer."
fi

exit 0
