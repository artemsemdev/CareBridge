#!/usr/bin/env bash
# Verifies the carebridge-context template (#174). It generates a context into a throwaway copy of the repository,
# then checks that:
#   - the generated files are complete and have no template leftovers;
#   - restoring the generated projects writes their NuGet lock files and changes no other lock file except those of
#     Architecture.Tests and Contracts.Tests, which reference every context (#172);
#   - the generated projects restore in locked mode and build with warnings as errors and are formatted;
#   - the OpenAPI document the build writes is still the SPA's fixture of the template (#53);
#   - the generated tests pass, including the Docker tests;
#   - the architecture tests pass, with no test skipped (the skip policy once a context exists);
#   - the contract tests pass, against the schema and snapshot that the template ships.
# The repository itself is never written to, so src/Contexts stays as it is.
#
#   scripts/ci/verify-context-template.sh [ContextName]     # default: TemplateCheck
#
# Needs Docker: the generated tests run PostgreSQL 18 and the Service Bus emulator in Testcontainers.
# CAREBRIDGE_REQUIRE_DOCKER=true is set, so a missing Docker engine fails those tests instead of skipping them.
#
# Environment:
#   CONFIGURATION              Build configuration. Default: Release.
#   CONTEXT_TEMPLATE_WORK_DIR  Folder for the copy and the template hive, kept after the run so you can inspect it.
#                              Default: a temporary folder that is removed at the end.
#
# Compatible with the macOS system bash 3.2.
set -euo pipefail

repo_root="$(cd "$(dirname "${BASH_SOURCE[0]}")/../.." && pwd)"
name="${1:-TemplateCheck}"
configuration="${CONFIGURATION:-Release}"
# The template's contextKebabName symbol: TemplateCheck -> template-check.
kebab="$(printf '%s' "$name" | sed -E 's/([a-z0-9])([A-Z])/\1-\2/g' | tr '[:upper:]' '[:lower:]')"

if [ -n "${CONTEXT_TEMPLATE_WORK_DIR:-}" ]; then
  work="$CONTEXT_TEMPLATE_WORK_DIR"
  rm -rf "$work"
  mkdir -p "$work"
else
  work="$(mktemp -d "${RUNNER_TEMP:-${TMPDIR:-/tmp}}/carebridge-context.XXXXXX")"
  trap 'rm -rf "$work"' EXIT
fi
# The physical path: on macOS the temporary folder is behind a symlink (/var -> /private/var). dotnet resolves the
# relative project paths of the restores below against the physical current directory, while the build gets the
# solution path as written. If the two spellings differ, the locked restore sees other projects and fails (NU1004).
work="$(cd "$work" && pwd -P)"
copy="$work/repo"
hive="$work/template-hive"

started=$SECONDS
in_group=false
# A collapsible log section per step in GitHub Actions; a header with the elapsed time elsewhere.
section() {
  end_section
  if [ "${GITHUB_ACTIONS:-}" = "true" ]; then
    echo "::group::$1"
    in_group=true
  else
    echo "==> $1 ($((SECONDS - started)) s)"
  fi
}
end_section() {
  if [ "$in_group" = "true" ]; then
    echo "::endgroup::"
    in_group=false
  fi
}
fail() {
  end_section
  if [ "${GITHUB_ACTIONS:-}" = "true" ]; then
    echo "::error title=Context template::$1"
  else
    echo "error: $1" >&2
  fi
  exit 1
}

section "Copy the repository (tracked and untracked files, not ignored ones) to $copy"
mkdir -p "$copy"
(
  cd "$repo_root"
  git ls-files -z --cached --others --exclude-standard |
    while IFS= read -r -d '' file; do
      # Deleted but not yet committed files are still listed by --cached.
      if [ -e "$file" ]; then
        printf '%s\0' "$file"
      fi
    done |
    tar -cf - --null -T -
) | tar -xf - -C "$copy"
[ -z "$(find "$copy/src/Contexts" -name '*.csproj' 2>/dev/null)" ] ||
  echo "note: src/Contexts already holds projects; they are built and tested with the generated context."

section "Generate $name from templates/carebridge-context (template hive: $hive)"
# A private hive: the template is never installed for the user running the script.
dotnet new install "$copy/templates/carebridge-context" --debug:custom-hive "$hive"
(cd "$copy" && dotnet new carebridge-context -n "$name" -o . --debug:custom-hive "$hive")

section "Check the generated files"
context_dir="src/Contexts/$name"
projects="$context_dir/$name.Domain/$name.Domain.csproj
$context_dir/$name.Contracts/$name.Contracts.csproj
$context_dir/$name.Api/$name.Api.csproj
$context_dir/$name.Migrator/$name.Migrator.csproj
tests/$name.Domain.Tests/$name.Domain.Tests.csproj
tests/$name.Api.Tests/$name.Api.Tests.csproj
tests/$name.Integration.Tests/$name.Integration.Tests.csproj"
generated="$projects
$context_dir/README.md
$context_dir/$name.Api/Infrastructure/Persistence/${name}DbContext.cs
$context_dir/$name.Api/Infrastructure/Persistence/Migrations/${name}DbContextModelSnapshot.cs
$context_dir/$name.Api/Infrastructure/Telemetry/${name}Telemetry.cs
tests/$name.Api.Tests/Security/AuthorizationMatrixTests.cs
tests/$name.Domain.Tests/stryker-config.json
contracts/events/carebridge.$kebab.example-item-opened.v1.schema.json
tests/Contracts.Tests/Snapshots/carebridge.$kebab.example-item-opened.v1.schema.verified.json"
for file in $generated; do
  [ -f "$copy/$file" ] || fail "the template did not generate $file"
done
# The template's own README documents the template; it must not overwrite the repository's README.
cmp -s "$copy/README.md" "$repo_root/README.md" || fail "the template overwrote README.md"
generated_dirs="$copy/$context_dir $copy/tests/$name.Domain.Tests $copy/tests/$name.Api.Tests $copy/tests/$name.Integration.Tests"
# shellcheck disable=SC2086 # the folders have no spaces
if grep -rIn -E 'SampleContext|sample-context' $generated_dirs; then
  fail "the generated files still name the template's SampleContext (see above)"
fi
# The building blocks the template wires in (#37 ServiceDefaults, #38 data, #39 messaging, #42 observability,
# #50 security).
# shellcheck disable=SC2086
if grep -rIn -E 'TODO\(#(37|38|39|42|50)\)' $generated_dirs; then
  fail "the generated files still have TODOs for #37, #38, #39, #42 or #50 (see above)"
fi

section "Write the lock files of the generated projects (NuGet lock files, #172)"
# The template ships no packages.lock.json: a context gets its lock files from its first restore, as a developer's
# does after `dotnet new` (templates/carebridge-context/README.md). Architecture.Tests and Contracts.Tests reference
# every context through wildcards, so their lock files change too. Only these projects restore outside locked mode
# here; every other lock file in the copy must come out unchanged, and the build below restores in locked mode.
lock_writers="$projects
tests/Architecture.Tests/Architecture.Tests.csproj
tests/Contracts.Tests/Contracts.Tests.csproj"
for project in $lock_writers; do
  (cd "$copy" && dotnet restore "$project" -p:RestoreLockedMode=false)
done
for project in $projects; do
  [ -f "$copy/$(dirname "$project")/packages.lock.json" ] || fail "the restore wrote no lock file for $project"
done
stale=""
while IFS= read -r lock_file; do
  case "$lock_file" in
    tests/Architecture.Tests/* | tests/Contracts.Tests/*) ;;
    *) cmp -s "$repo_root/$lock_file" "$copy/$lock_file" || stale="$stale $lock_file" ;;
  esac
done < <(cd "$repo_root" && git ls-files --cached --others --exclude-standard -- '*packages.lock.json')
[ -z "$stale" ] || fail "restoring the generated context changed existing lock files:$stale. Run 'dotnet restore CareBridge.slnx' and commit the lock files."

section "Build the generated projects, Architecture.Tests and Contracts.Tests (warnings as errors, locked restore)"
solution="$copy/context-template-check.slnx"
(cd "$copy" && dotnet new sln --format slnx -n context-template-check >/dev/null)
# --include-references false: see section 4 of docs/developer/solution-structure.md. The referenced building blocks
# are built anyway.
# shellcheck disable=SC2086
(cd "$copy" && dotnet sln "$solution" add --include-references false $projects \
  tests/Architecture.Tests/Architecture.Tests.csproj tests/Contracts.Tests/Contracts.Tests.csproj >/dev/null)
dotnet build "$solution" --configuration "$configuration" -warnaserror -p:RestoreLockedMode=true

section "Check formatting (dotnet format --verify-no-changes)"
dotnet format "$solution" --verify-no-changes

section "Compare the build-time OpenAPI document with the SPA's fixture of the template"
# The SPA proves its generated API client (#53) on this template's API: src/Frontend generates types and MSW handlers
# from sample-context.v1.json, the document the build writes for a context named SampleContext. The document must not
# drift from the template, so compare it with the one just built, the context name put back. Trailing newlines are
# ignored. If the template's API changed on purpose, refresh the fixture (src/shared/api/README.md in src/Frontend).
built_openapi="$copy/artifacts/openapi/$name.json"
fixture_openapi="src/Frontend/src/shared/api/__fixtures__/sample-context.v1.json"
[ -f "$built_openapi" ] || fail "the build wrote no OpenAPI document at artifacts/openapi/$name.json"
if ! diff -u --label "$fixture_openapi" --label "artifacts/openapi/$name.json (as SampleContext)" \
  <(printf '%s\n' "$(cat "$copy/$fixture_openapi")") \
  <(printf '%s\n' "$(sed -e "s/$name/SampleContext/g" -e "s/$kebab/sample-context/g" "$built_openapi")"); then
  fail "the template's OpenAPI document no longer matches $fixture_openapi (see the diff above)"
fi

section "Run the generated tests (Docker required)"
export CAREBRIDGE_REQUIRE_DOCKER=true
failed=""
for project in tests/$name.Domain.Tests/$name.Domain.Tests.csproj tests/$name.Api.Tests/$name.Api.Tests.csproj tests/$name.Integration.Tests/$name.Integration.Tests.csproj; do
  if ! (cd "$copy" && dotnet test "$project" --configuration "$configuration" --no-build); then
    failed="$failed $(basename "$project" .csproj)"
  fi
done
[ -z "$failed" ] || fail "generated tests failed in:$failed"

section "Run the architecture tests and enforce the skip policy"
(cd "$copy" && scripts/ci/run-tests.sh architecture --no-build)
(cd "$copy" && scripts/ci/check-architecture-skips.sh)

section "Run the contract tests"
(cd "$copy" && scripts/ci/run-tests.sh contract --no-build)

end_section
echo "The carebridge-context template generated $name, which builds, is formatted and passes its tests, the architecture tests and the contract tests ($((SECONDS - started)) s)."
