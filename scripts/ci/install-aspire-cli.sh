#!/usr/bin/env bash
# Installs the Aspire CLI and extracts its bundle (DCP and the dashboard) for CI (#44).
#
# Aspire 17 AppHosts resolve DCP and the dashboard from the Aspire CLI bundle when they are *built*, so this must run
# before 'dotnet build' in any job that builds an AppHost (the solution contains two). It installs the CLI as a .NET
# global tool from nuget.org, at the version of the Aspire.Hosting.AppHost package in Directory.Packages.props, so the
# CLI always matches the AppHost packages that Dependabot updates.
#
# Locally, install the CLI as described in docs/developer/local-development.md instead.
set -euo pipefail

repo_root="$(cd "$(dirname "${BASH_SOURCE[0]}")/../.." && pwd)"

version="$(sed -n 's/.*<PackageVersion Include="Aspire\.Hosting\.AppHost" Version="\([^"]*\)".*/\1/p' \
  "$repo_root/Directory.Packages.props")"
if [ -z "$version" ]; then
  echo "Could not read the Aspire.Hosting.AppHost version from Directory.Packages.props." >&2
  exit 1
fi

tools="$HOME/.dotnet/tools"
dotnet tool install --global Aspire.Cli --version "$version"

# Make the CLI visible to the following steps: the AppHost build looks for 'aspire' on PATH.
if [ -n "${GITHUB_PATH:-}" ]; then
  echo "$tools" >> "$GITHUB_PATH"
fi

# 'aspire setup' extracts the bundle now instead of lazily on first use, so a broken bundle fails here, visibly.
"$tools/aspire" setup
"$tools/aspire" --version
