#!/usr/bin/env bash
#
# Cuts a CareBridge release with release-please (#46). The maintainer runs it with their own GitHub login, so the
# release pull request, its commit, the tag and the GitHub release are authored by the maintainer and not by a bot.
# The flow per milestone, the version scheme and the release notes: docs/developer/releasing.md.
#
# Usage:
#   scripts/release.sh release-pr     [--dry-run] [--preview-ref <git-ref>] [--yes]
#   scripts/release.sh github-release [--dry-run] [--title <text>] [--yes]
#
#   release-pr       Opens or updates the release pull request against master: the next version in
#                    .release-please-manifest.json and a new CHANGELOG.md entry, built from the Conventional Commit
#                    subjects since the last release (release-please-config.json).
#   github-release   Run after the release pull request is squash-merged. Tags the merge commit, creates the GitHub
#                    release as a draft with the release-please notes, appends .github/release-notes-template.md
#                    (Known limitations) and publishes it: as a pre-release for -alpha, -beta and -rc versions.
#
# Options:
#   --dry-run              Print what would happen. Nothing is changed on GitHub or in this clone (GitHub is only read).
#   --preview-ref <ref>    release-pr --dry-run only: use the configuration and the history of <ref> in this clone,
#                          as if it were master on GitHub. Previews unmerged configuration changes; CI uses it to
#                          validate the configuration. Needs the full history (not a shallow clone). Works in a
#                          throwaway copy under $TMPDIR.
#   --title <text>         github-release only: the release title becomes "v<version> — <text>", for example
#                          --title "Platform Foundation". Default: "v<version>".
#   --yes                  Do not ask before changing anything on GitHub.
#
# Environment:
#   GH_TOKEN               GitHub token to use. Default: the token of the GitHub CLI login (gh auth token).
#   RELEASE_REPO           The GitHub repository (owner/name). Default: artemsemdev/CareBridge.
#
# Requires git, the GitHub CLI (gh) and Node.js 22 or later (npx). release-please runs through npx at the exact
# version pinned below, with npm lifecycle scripts disabled. Compatible with the macOS system bash 3.2.

set -euo pipefail

# The release-please version, exact. The release-config job in .github/workflows/ci.yml reads it from this line and
# checks that the "$schema" URL in release-please-config.json names the same version.
release_please_version="17.11.2"

repo="${RELEASE_REPO:-artemsemdev/CareBridge}"
target_branch="master"
config_file="release-please-config.json"
manifest_file=".release-please-manifest.json"
template_file=".github/release-notes-template.md"

repo_root="$(cd "$(dirname "${BASH_SOURCE[0]}")/.." && pwd)"

usage() {
  sed -n 's/^# \{0,1\}//; /^Usage:/,/^Environment:/p' "$0" | sed '$d' >&2
  exit 2
}

die() {
  echo "release: $*" >&2
  exit 1
}

info() {
  echo "==> $*" >&2
}

[ $# -ge 1 ] || usage
command="$1"
shift
case "$command" in
  release-pr | github-release) ;;
  -h | --help | help) usage ;;
  *)
    echo "release: unknown command: $command" >&2
    usage
    ;;
esac

dry_run=false
preview_ref=""
title=""
assume_yes=false
while [ $# -gt 0 ]; do
  case "$1" in
    --dry-run) dry_run=true ;;
    --preview-ref)
      [ $# -ge 2 ] || die "--preview-ref needs a git ref"
      preview_ref="$2"
      shift
      ;;
    --title)
      [ $# -ge 2 ] || die "--title needs a text"
      title="$2"
      shift
      ;;
    --yes) assume_yes=true ;;
    -h | --help) usage ;;
    *) die "unknown option: $1 (see --help)" ;;
  esac
  shift
done

if [ -n "$preview_ref" ]; then
  [ "$command" = "release-pr" ] || die "--preview-ref works with release-pr only"
  [ "$dry_run" = true ] || die "--preview-ref needs --dry-run"
fi
if [ -n "$title" ] && [ "$command" != "github-release" ]; then
  die "--title works with github-release only"
fi

require() {
  command -v "$1" >/dev/null 2>&1 || die "$1 is required. $2"
}
require git "Install git."
require gh "Install the GitHub CLI: https://cli.github.com"
require node "Install Node.js 22 or later."
require npx "Install Node.js 22 or later (it includes npx)."
node_major="$(node -p 'process.versions.node.split(".")[0]')"
[ "$node_major" -ge 22 ] || die "release-please $release_please_version needs Node.js 22 or later; found $(node --version)."

work_dir="$(mktemp -d "${TMPDIR:-/tmp}/carebridge-release.XXXXXX")"
trap 'rm -rf "$work_dir"' EXIT

# One identity for release-please and gh. release-please reads --token from a file when given a path, so the token
# never shows up in the process list.
token="${GH_TOKEN:-}"
if [ -z "$token" ]; then
  token="$(gh auth token 2>/dev/null || true)"
fi
[ -n "$token" ] || die "no GitHub token: run 'gh auth login' or set GH_TOKEN."
export GH_TOKEN="$token"
token_file="$work_dir/token"
(umask 077 && printf '%s' "$token" >"$token_file")

# Runs the pinned release-please against $repo with the configuration in this repository. Extra arguments follow.
release_please() {
  local subcommand="$1"
  shift
  npm_config_ignore_scripts=true npm_config_update_notifier=false \
    npx --yes "release-please@$release_please_version" "$subcommand" \
    --token "$token_file" \
    --repo-url "$repo" \
    --config-file "$config_file" \
    --manifest-file "$manifest_file" \
    "$@"
}

# Reads a file from $target_branch on GitHub.
remote_file() {
  gh api -H "Accept: application/vnd.github.raw+json" "repos/$repo/contents/$1?ref=$target_branch"
}

# Prints the version in a .release-please-manifest.json read from stdin.
manifest_version() {
  node -e 'let s="";process.stdin.on("data",d=>s+=d).on("end",()=>process.stdout.write(String(JSON.parse(s)["."]||"")))'
}

# Prints "<id> <draft>" for the release with tag $1, or nothing. Drafts are listed for users with push access.
release_state() {
  gh api "repos/$repo/releases?per_page=100" --jq ".[] | select(.tag_name == \"$1\") | \"\(.id) \(.draft)\""
}

# Renders the release notes template $1 for version $2: drops comment-only lines and leading blank lines and fills
# in {{version}} and {{tag}}.
render_template() {
  grep -v -E '^[[:space:]]*<!--.*-->[[:space:]]*$' "$1" |
    sed -e "s/{{version}}/$2/g" -e "s/{{tag}}/v$2/g" |
    awk 'NF { started = 1 } started'
}

# Prints the version in the "<!-- reviewed-for: <version> -->" line of template $1.
reviewed_for() {
  sed -n 's/^<!-- reviewed-for: \(.*\) -->[[:space:]]*$/\1/p' "$1" | head -n 1
}

# Checks that the token belongs to a GitHub user (not an app or a bot) and prints its login.
acting_login() {
  local account
  account="$(gh api user --jq '"\(.type) \(.login)"' 2>/dev/null)" ||
    die "cannot read the GitHub user of the token. Use your own login (gh auth login), not an app or bot token."
  case "$account" in
    "User "*) printf '%s\n' "${account#User }" ;;
    *) die "the token belongs to '$account'. Releases must be authored by the maintainer: use your own login." ;;
  esac
}

confirm() {
  [ "$assume_yes" = true ] && return 0
  [ -t 0 ] || die "not asking without a terminal: pass --yes to $1."
  local answer
  printf '%s? [y/N] ' "$1" >&2
  read -r answer
  case "$answer" in
    y | Y | yes) ;;
    *) die "cancelled." ;;
  esac
}

# Builds a throwaway clone in which master is <ref>, for release-please's --local mode. release-please resets the
# clone's master to origin/master, so origin is a bare repository holding only <ref> as master and the tags.
prepare_preview_clone() {
  local sha
  sha="$(git -C "$repo_root" rev-parse --verify --quiet "$1^{commit}")" || die "unknown git ref: $1"
  git init --quiet --bare "$work_dir/origin.git"
  git -C "$repo_root" push --quiet --no-verify "$work_dir/origin.git" \
    "$sha:refs/heads/$target_branch" "refs/tags/*:refs/tags/*" ||
    die "cannot copy $1 into the preview clone (a shallow clone? fetch the full history first)."
  git clone --quiet --no-checkout "$work_dir/origin.git" "$work_dir/clone"
  info "Previewing $1 ($sha) as $target_branch"
}

run_release_pr() {
  if [ -n "$preview_ref" ]; then
    prepare_preview_clone "$preview_ref"
    info "Dry run: release-please $release_please_version release-pr (local preview, nothing is written)"
    release_please release-pr --target-branch "$target_branch" --dry-run --local --local-path "$work_dir/clone"
  elif [ "$dry_run" = true ]; then
    info "Dry run: release-please $release_please_version release-pr on $repo@$target_branch (nothing is written)"
    release_please release-pr --target-branch "$target_branch" --dry-run
  else
    local login
    login="$(acting_login)"
    confirm "Open or update the release pull request on $repo as $login"
    info "release-please $release_please_version release-pr on $repo@$target_branch as $login"
    release_please release-pr --target-branch "$target_branch"
  fi
}

run_github_release() {
  local manifest version tag state template notes reviewed prerelease make_latest name login release_id draft
  manifest="$(remote_file "$manifest_file")" ||
    die "cannot read $manifest_file from $target_branch on $repo. Is the release configuration merged?"
  version="$(printf '%s' "$manifest" | manifest_version)"
  [ -n "$version" ] || die "no version for \".\" in $manifest_file on $target_branch."
  if [ "$version" = "0.0.0" ]; then
    info "Nothing to release: no release pull request has been merged yet. Run: scripts/release.sh release-pr"
    return 0
  fi
  tag="v$version"
  case "$version" in
    *-*) prerelease=true make_latest=false ;;
    *) prerelease=false make_latest=true ;;
  esac
  name="$tag"
  [ -z "$title" ] || name="$tag — $title"

  template="$work_dir/template.md"
  remote_file "$template_file" >"$template" || die "cannot read $template_file from $target_branch."
  reviewed="$(reviewed_for "$template")"

  state="$(release_state "$tag")"
  case "$state" in
    *" false")
      info "$tag is already published: https://github.com/$repo/releases/tag/$tag"
      return 0
      ;;
    *" true") info "Found the draft release $tag; it gets the notes appended and is published." ;;
    "") info "Next release: $tag (prerelease: $prerelease)" ;;
    *) die "unexpected release state for $tag: $state" ;;
  esac

  if [ "$dry_run" = true ]; then
    if [ -z "$state" ]; then
      info "Dry run: release-please $release_please_version github-release (nothing is written)"
      release_please github-release --target-branch "$target_branch" --dry-run
    fi
    info "Would publish \"$name\" (prerelease: $prerelease) with these notes appended from $template_file:"
    render_template "$template" "$version"
    [ "$reviewed" = "$version" ] ||
      die "$template_file is reviewed for '$reviewed', not $version: update Known limitations before releasing."
    return 0
  fi

  [ "$reviewed" = "$version" ] ||
    die "$template_file is reviewed for '$reviewed', not $version: update Known limitations and set reviewed-for in a pull request first."

  login="$(acting_login)"
  confirm "Tag and publish $tag on $repo as $login"

  if [ -z "$state" ]; then
    info "release-please $release_please_version github-release: tag $tag and create the draft release"
    release_please github-release --target-branch "$target_branch"
    state="$(release_state "$tag")"
    case "$state" in
      *" true") ;;
      "") die "release-please created no release for $tag. Is the release pull request merged and labeled 'autorelease: pending'?" ;;
      *) die "expected a draft release for $tag, found: $state" ;;
    esac
  fi
  release_id="${state% *}"
  draft="${state#* }"
  [ "$draft" = true ] || die "release $tag is not a draft."

  notes="$work_dir/notes.md"
  {
    gh api "repos/$repo/releases/$release_id" --jq '.body // ""'
    printf '\n\n'
    render_template "$template" "$version"
  } >"$notes"

  info "Publishing \"$name\" (prerelease: $prerelease)"
  gh api --method PATCH "repos/$repo/releases/$release_id" \
    -f "name=$name" \
    -F "body=@$notes" \
    -F "draft=false" \
    -F "prerelease=$prerelease" \
    -f "make_latest=$make_latest" \
    --jq '.html_url'
}

cd "$repo_root"
case "$command" in
  release-pr) run_release_pr ;;
  github-release) run_github_release ;;
esac
