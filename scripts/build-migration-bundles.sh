#!/usr/bin/env bash
#
# Builds one EF Core migration bundle (an `efbundle` executable) per DbContext into artifacts/bundles/.
# Container Apps jobs run these bundles to migrate each context's database before a new revision takes traffic
# (ADR-017, #59). See docs/developer/data-access.md.
#
# Usage:
#   scripts/build-migration-bundles.sh                      # every context under src/Contexts that has migrations
#   scripts/build-migration-bundles.sh <project> [...]      # the given projects (.csproj file or its folder)
#
# A project's contexts are found from its EF Core model snapshots (Migrations/<Context>ModelSnapshot.cs). Each
# project is also its own startup project: it carries the design-time factory
# (CareBridgeDesignTimeDbContextFactory), so `dotnet ef` needs no host or connection string to build the bundle.
#
# Environment:
#   BUNDLE_RUNTIME        Target runtime for a self-contained bundle, for example linux-x64 or linux-arm64 for
#                         Container Apps. Empty (default): a framework-dependent bundle for this machine.
#                         Either way the runtime must be one of CareBridgeBundleRuntimeIdentifiers in
#                         Directory.Build.props, which the lock files record (NU1004 otherwise).
#   BUNDLE_CONFIGURATION  Build configuration. Default: Release.
#   BUNDLE_OUTPUT_DIR     Output folder. Default: artifacts/bundles (gitignored).
#
# Run a bundle with the connection string of the target database, for example:
#   artifacts/bundles/SampleDbContext.efbundle --connection "$CONNECTION_STRING"
#
# Compatible with the macOS system bash 3.2.

set -euo pipefail

repo_root="$(cd "$(dirname "${BASH_SOURCE[0]}")/.." && pwd)"
configuration="${BUNDLE_CONFIGURATION:-Release}"
runtime="${BUNDLE_RUNTIME:-}"
output_dir="${BUNDLE_OUTPUT_DIR:-$repo_root/artifacts/bundles}"

# Resolves a .csproj path, or a folder holding exactly one, to an absolute .csproj path.
resolve_project() {
  local path="$1"
  if [ -d "$path" ]; then
    local found
    found="$(find "$path" -maxdepth 1 -name '*.csproj' | head -n 2)"
    if [ -z "$found" ] || [ "$(printf '%s\n' "$found" | wc -l | tr -d ' ')" != "1" ]; then
      echo "error: $path must contain exactly one .csproj file" >&2
      return 1
    fi
    path="$found"
  fi
  if [ ! -f "$path" ]; then
    echo "error: project not found: $path" >&2
    return 1
  fi
  echo "$(cd "$(dirname "$path")" && pwd)/$(basename "$path")"
}

# Prints the folder of the nearest .csproj at or above the given folder.
project_folder_of() {
  local dir="$1"
  while [ "$dir" != "/" ] && [ "$dir" != "$repo_root" ]; do
    if ls "$dir"/*.csproj >/dev/null 2>&1; then
      echo "$dir"
      return 0
    fi
    dir="$(dirname "$dir")"
  done
  return 1
}

projects=()
if [ "$#" -gt 0 ]; then
  for argument in "$@"; do
    projects+=("$(resolve_project "$argument")")
  done
elif [ -d "$repo_root/src/Contexts" ]; then
  while IFS= read -r snapshot; do
    folder="$(project_folder_of "$(dirname "$snapshot")")" || continue
    project="$(resolve_project "$folder")"
    case " ${projects[*]-} " in
      *" $project "*) ;;
      *) projects+=("$project") ;;
    esac
  done < <(find "$repo_root/src/Contexts" -name '*ModelSnapshot.cs' -not -path '*/bin/*' -not -path '*/obj/*' | sort)
fi

if [ "${#projects[@]}" -eq 0 ]; then
  echo "No EF Core migrations found under src/Contexts: there are no migration bundles to build."
  exit 0
fi

cd "$repo_root"
dotnet tool restore >/dev/null
mkdir -p "$output_dir"

runtime_arguments=()
if [ -n "$runtime" ]; then
  runtime_arguments=(--self-contained --target-runtime "$runtime")
fi

built=0
for project in "${projects[@]}"; do
  project_dir="$(dirname "$project")"
  contexts="$(find "$project_dir" -name '*ModelSnapshot.cs' -not -path '*/bin/*' -not -path '*/obj/*' -exec basename {} ModelSnapshot.cs \; | sort)"
  if [ -z "$contexts" ]; then
    echo "error: $project has no EF Core migrations (no *ModelSnapshot.cs)" >&2
    exit 1
  fi

  # dotnet ef reads the project's MSBuild metadata before it builds, which needs restored assets on a fresh clone.
  # The restore is locked (#172): a bundle is a deployable artifact, so its packages must be the ones in the
  # committed lock files, with their content hashes. The runtime is passed as RuntimeIdentifier, not with --runtime:
  # `dotnet restore --runtime` replaces the project's RuntimeIdentifiers, so the lock file, which records all of
  # them (CareBridgeBundleRuntimeIdentifiers in Directory.Build.props), would no longer match and the restore would
  # fail with NU1004. A runtime outside that list fails the same way.
  dotnet restore "$project" --locked-mode ${runtime:+"-p:RuntimeIdentifier=$runtime"}

  for context in $contexts; do
    bundle="$output_dir/$context.efbundle"
    echo "==> $context ($(basename "$project")) -> ${bundle#"$repo_root"/}${runtime:+ [$runtime]}"
    dotnet ef migrations bundle \
      --project "$project" \
      --startup-project "$project" \
      --context "$context" \
      --configuration "$configuration" \
      --output "$bundle" \
      --force \
      ${runtime_arguments[@]+"${runtime_arguments[@]}"}
    built=$((built + 1))
  done
done

echo "Built $built migration bundle(s) in ${output_dir#"$repo_root"/}."
