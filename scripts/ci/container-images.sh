#!/usr/bin/env bash
# Builds, checks and describes the CareBridge container images (#58, docs/deployment/container-images.md). The images
# workflow (.github/workflows/images.yml) calls it once per image; run it locally to reproduce a job:
#
#   scripts/ci/container-images.sh list            # the images as JSON: [{"name":"bff","project":"...","spa":true}]
#   scripts/ci/container-images.sh build bff       # dotnet publish -t:PublishContainer, then the size and user checks
#   scripts/ci/container-images.sh smoke bff       # runs the image on a read-only root filesystem and probes it
#   scripts/ci/container-images.sh sbom bff        # SPDX JSON SBOM with Syft
#   scripts/ci/container-images.sh clean bff       # removes the local image and its files
#
# An image exists for every project under src/ or tools/ that sets <CareBridgeImageName> in its project file
# (Directory.Build.targets); nothing here lists them by name. The image of a project with the CareBridgeAddSpaToPublish target (the BFF) also
# contains the SPA: run `pnpm build` in src/Frontend first.
#
# Output, under artifacts/images/ (gitignored):
#   <name>.tar           the image as built by the .NET SDK (docker archive with compressed layers); also loaded
#                        into the local Docker engine as carebridge-<name>:<tag>
#   <name>.spdx.json     the SBOM (sbom)
#
# Environment:
#   CAREBRIDGE_IMAGE_TAG          tag of the local image (default: sha-<first 7 characters of the commit>)
#   CAREBRIDGE_IMAGE_RID          runtime identifier of the image (default: linux-x64, the platform of Azure Container
#                                 Apps; linux-arm64 builds a native image on Apple silicon)
#   CAREBRIDGE_IMAGE_SIZE_LIMIT_MB  size limit of the compressed image in MB (default: 120)
#   CAREBRIDGE_SMOKE_POSTGRES_IMAGE  PostgreSQL image of the migrator and context API smoke tests (default: postgres:18,
#                                 as the AppHost)
#
# Requirements: the .NET SDK, Docker, python3; syft for 'sbom' (.github/actions/install-syft in CI).
# Exit codes: 0 success, 1 a failed check, 2 usage or missing tools.
set -euo pipefail

usage() {
  echo "Usage: $0 list | build <name> | smoke <name> | sbom <name> | clean <name>" >&2
  exit 2
}

[ $# -ge 1 ] || usage
command="$1"
name="${2:-}"

repo_root="$(cd "$(dirname "${BASH_SOURCE[0]}")/../.." && pwd)"
cd "$repo_root"

out_dir="artifacts/images"
rid="${CAREBRIDGE_IMAGE_RID:-linux-x64}"
size_limit_mb="${CAREBRIDGE_IMAGE_SIZE_LIMIT_MB:-120}"
postgres_image="${CAREBRIDGE_SMOKE_POSTGRES_IMAGE:-postgres:18}"
spa_dist="$repo_root/src/Frontend/dist"

# Prints "<name> <project path>" for every project with an image.
image_projects() {
  local project image
  while IFS= read -r project; do
    image="$(sed -n 's:.*<CareBridgeImageName>\([a-z0-9-]*\)</CareBridgeImageName>.*:\1:p' "$project" | head -n 1)"
    if [ -n "$image" ]; then
      echo "$image $project"
    fi
  done < <(find src tools -name '*.csproj' -not -path '*/bin/*' -not -path '*/obj/*' | LC_ALL=C sort)
}

project_of() {
  image_projects | awk -v name="$1" '$1 == name { print $2 }'
}

has_spa() {
  grep -q 'Name="CareBridgeAddSpaToPublish"' "$1"
}

image_tag() {
  if [ -n "${CAREBRIDGE_IMAGE_TAG:-}" ]; then
    echo "$CAREBRIDGE_IMAGE_TAG"
  else
    local sha
    sha="${GITHUB_SHA:-$(git rev-parse HEAD)}"
    echo "sha-$(printf '%s' "$sha" | cut -c1-7)"
  fi
}

require() {
  if ! command -v "$1" >/dev/null 2>&1; then
    echo "$1 is required for '$command'. $2" >&2
    exit 2
  fi
}

# Appends a line to the GitHub Actions job summary, when there is one.
summary() {
  if [ -n "${GITHUB_STEP_SUMMARY:-}" ]; then
    echo "$1" >>"$GITHUB_STEP_SUMMARY"
  fi
}

resolve() {
  [ -n "$name" ] || usage
  project="$(project_of "$name")"
  if [ -z "$project" ]; then
    echo "No project sets <CareBridgeImageName>$name</CareBridgeImageName>. Images: $(image_projects | awk '{ print $1 }' | tr '\n' ' ')" >&2
    exit 2
  fi
  repository="carebridge-$name"
  tag="$(image_tag)"
  image="$repository:$tag"
  archive="$out_dir/$name.tar"
}

# Sum of the compressed layer sizes in the SDK's docker archive: what a registry stores and a node pulls.
compressed_size() {
  python3 -I - "$1" <<'EOF'
import json
import sys
import tarfile

with tarfile.open(sys.argv[1]) as archive:
    manifest = json.load(archive.extractfile("manifest.json"))
    layers = {layer for image in manifest for layer in image["Layers"]}
    print(sum(archive.getmember(layer).size for layer in layers))
EOF
}

mb() {
  awk -v bytes="$1" 'BEGIN { printf "%.1f", bytes / 1000000 }'
}

cmd_list() {
  local first=true image project spa
  printf '['
  while read -r image project; do
    spa=false
    if has_spa "$project"; then
      spa=true
    fi
    if [ "$first" = true ]; then first=false; else printf ','; fi
    printf '{"name":"%s","project":"%s","spa":%s}' "$image" "$project" "$spa"
  done < <(image_projects)
  printf ']\n'
}

cmd_build() {
  resolve
  require dotnet "Install the .NET SDK pinned in global.json."
  require docker "Install Docker and start it."
  mkdir -p "$out_dir"
  rm -f "$archive"

  # Framework-dependent and portable (no RuntimeIdentifier), so the restore stays the locked, RID-less one of the
  # lock files. The image runs 'dotnet <app>.dll', so the native launcher of the build machine is left out.
  local args=(
    publish "$project"
    --configuration Release
    -t:PublishContainer
    -p:ContainerRuntimeIdentifier="$rid"
    -p:ContainerImageTags="$tag"
    -p:ContainerArchiveOutputPath="$repo_root/$archive"
    -p:UseAppHost=false
    -nologo
  )
  if has_spa "$project"; then
    if [ ! -f "$spa_dist/index.html" ]; then
      echo "The $name image contains the SPA, but $spa_dist has no build. Run 'pnpm install --frozen-lockfile && pnpm build' in src/Frontend first." >&2
      exit 1
    fi
    args+=(-p:CareBridgeSpaDist="$spa_dist")
  fi

  echo "Building $image ($rid) from $project..."
  dotnet "${args[@]}"
  docker load --input "$archive"

  local failed=false user size compressed limit source revision base
  user="$(docker image inspect --format '{{.Config.User}}' "$image")"
  size="$(docker image inspect --format '{{.Size}}' "$image")"
  compressed="$(compressed_size "$archive")"
  limit=$((size_limit_mb * 1000000))
  base="$(docker image inspect --format '{{index .Config.Labels "org.opencontainers.image.base.name"}}' "$image")"
  source="$(docker image inspect --format '{{index .Config.Labels "org.opencontainers.image.source"}}' "$image")"
  revision="$(docker image inspect --format '{{index .Config.Labels "org.opencontainers.image.revision"}}' "$image")"

  echo "Image:              $image"
  echo "Base image:         $base"
  echo "User:               ${user:-<none>}"
  echo "Size (compressed):  $(mb "$compressed") MB (limit $size_limit_mb MB)"
  echo "Size (on disk):     $(mb "$size") MB"
  echo "Source, revision:   $source $revision"

  case "$user" in
    "" | root | 0 | 0:* | root:*)
      echo "::error::$image runs as '${user:-root}'. Images must run as a non-root user (ContainerUser, Directory.Build.targets)." >&2
      failed=true
      ;;
  esac
  if [ "$compressed" -ge "$limit" ]; then
    echo "::error::$image is $(mb "$compressed") MB compressed, over the limit of $size_limit_mb MB." >&2
    failed=true
  fi
  if [ -z "$source" ] || [ -z "$revision" ]; then
    echo "::error::$image has no org.opencontainers.image.source or .revision label (PublishRepositoryUrl, Source Link)." >&2
    failed=true
  fi

  summary "### Image \`$image\`"
  summary ""
  summary "| Base image | User | Compressed | On disk | Revision |"
  summary "|---|---|---|---|---|"
  summary "| \`$base\` | \`$user\` | $(mb "$compressed") MB (limit $size_limit_mb MB) | $(mb "$size") MB | \`$revision\` |"
  summary ""

  if [ -n "${GITHUB_OUTPUT:-}" ]; then
    {
      echo "image=$image"
      echo "archive=$archive"
    } >>"$GITHUB_OUTPUT"
  fi

  [ "$failed" = false ] || exit 1
}

# Containers and the network that the smoke test created, removed on exit.
smoke_containers=()
smoke_network=""
smoke_cleanup() {
  local container
  for container in "${smoke_containers[@]+"${smoke_containers[@]}"}"; do
    docker rm --force "$container" >/dev/null 2>&1 || true
  done
  if [ -n "$smoke_network" ]; then
    docker network rm "$smoke_network" >/dev/null 2>&1 || true
  fi
}

# The hardening every smoke run uses: a read-only root filesystem with a small tmpfs on /tmp (the only writable
# path), no Linux capabilities and no privilege escalation. The image's own user (UID 1654) is kept.
hardened=(--read-only --tmpfs "/tmp:rw,noexec,nosuid,size=64m" --cap-drop ALL --security-opt no-new-privileges)

smoke_fail() {
  echo "::error::Smoke test of $image failed: $1" >&2
  local container
  for container in "${smoke_containers[@]+"${smoke_containers[@]}"}"; do
    echo "--- docker logs $container" >&2
    docker logs "$container" 2>&1 | tail -n 60 >&2 || true
  done
  exit 1
}

# Runs a query in the smoke test's PostgreSQL container and prints the rows, one per line, without decoration.
psql_rows() {
  docker exec "$1" psql --username postgres --dbname "$2" --tuples-only --no-align --quiet --command "$3"
}

# Every table, column, index and constraint outside the system schemas, sorted: what a migration changes.
schema_query="
select 'column ' || table_schema || '.' || table_name || '.' || column_name || ' ' || data_type || ' ' || is_nullable
  from information_schema.columns where table_schema not in ('pg_catalog', 'information_schema')
union all
select 'index ' || schemaname || '.' || indexname || ' ' || indexdef
  from pg_indexes where schemaname not in ('pg_catalog', 'information_schema')
union all
select 'constraint ' || connamespace::regnamespace || '.' || conname || ' ' || pg_get_constraintdef(oid)
  from pg_constraint where connamespace::regnamespace::text not in ('pg_catalog', 'information_schema')
order by 1"

# Starts a throwaway PostgreSQL container with an empty database on the smoke network and waits until it accepts TCP
# connections. Sets $postgres (the container) and $connection (its connection string from the smoke network).
start_postgres() {
  local database="$1" password
  # A throwaway password for a throwaway container, generated per run; it is never stored.
  password="$(python3 -I -c 'import secrets; print(secrets.token_hex(16))')"
  smoke_network="carebridge-smoke-$name-$$"
  postgres="carebridge-smoke-$name-postgres-$$"
  docker network create "$smoke_network" >/dev/null
  smoke_containers+=("$postgres")
  docker run --detach --name "$postgres" --network "$smoke_network" \
    --env POSTGRES_PASSWORD="$password" --env POSTGRES_DB="$database" "$postgres_image" >/dev/null

  # pg_isready over TCP: the image's init script runs a temporary server on the Unix socket only, so a TCP answer
  # means the real server is up.
  local ready=false attempt
  for attempt in $(seq 1 60); do
    if docker exec "$postgres" pg_isready --host 127.0.0.1 --username postgres --dbname "$database" >/dev/null 2>&1; then
      ready=true
      break
    fi
    sleep 1
  done
  [ "$ready" = true ] || smoke_fail "PostgreSQL did not become ready after $attempt attempts"
  connection="Host=$postgres;Port=5432;Database=$database;Username=postgres;Password=$password"
}

# A migrator, run the way the Container Apps job runs it before a deployment (#59): with only its connection string,
# against an empty PostgreSQL database. It must exit with 0 and leave the schema and the EF Core migration history
# behind. A second run against the migrated database, which is what every later deployment does, must also exit with 0
# and change nothing.
smoke_migrator() {
  local group database connection postgres status=0
  group="${name%-migrator}"
  database="$(printf '%s' "$group" | tr '-' '_')"
  start_postgres "$database"

  local run migrator
  for run in 1 2; do
    if [ "$run" = 1 ]; then
      echo "Run 1: $image against an empty database, on a read-only root filesystem..."
    else
      echo "Run 2: $image against the migrated database (idempotency)..."
    fi
    migrator="carebridge-smoke-$name-$$-$run"
    smoke_containers+=("$migrator")
    status=0
    docker run --name "$migrator" --network "$smoke_network" "${hardened[@]}" \
      --env "ConnectionStrings__$group-db=$connection" "$image" || status=$?
    [ "$status" -eq 0 ] || smoke_fail "run $run of the migrator exited with $status"

    if [ "$run" = 1 ]; then
      local tables history schema
      tables="$(psql_rows "$postgres" "$database" \
        "select count(*) from information_schema.tables where table_schema not in ('pg_catalog', 'information_schema')")"
      [ "$tables" -gt 0 ] || smoke_fail "the migrator exited with 0 but created no tables"
      [ "$(psql_rows "$postgres" "$database" "select to_regclass('public.\"__EFMigrationsHistory\"') is not null")" = t ] ||
        smoke_fail "the migrator exited with 0 but there is no __EFMigrationsHistory table"
      history="$(psql_rows "$postgres" "$database" 'select migration_id from "__EFMigrationsHistory" order by 1')"
      [ -n "$history" ] || smoke_fail "the migrator exited with 0 but recorded no migration in __EFMigrationsHistory"
      schema="$(psql_rows "$postgres" "$database" "$schema_query")"
      echo "Run 1 exited with 0: $tables tables, migrations applied: $(printf '%s' "$history" | tr '\n' ' ')"
    else
      local history_after schema_after
      history_after="$(psql_rows "$postgres" "$database" 'select migration_id from "__EFMigrationsHistory" order by 1')"
      schema_after="$(psql_rows "$postgres" "$database" "$schema_query")"
      [ "$history_after" = "$history" ] ||
        smoke_fail "run 2 changed the migration history:"$'\n'"$(diff <(echo "$history") <(echo "$history_after") || true)"
      [ "$schema_after" = "$schema" ] ||
        smoke_fail "run 2 changed the schema:"$'\n'"$(diff <(echo "$schema") <(echo "$schema_after") || true)"
      echo "Run 2 exited with 0 and changed nothing: the same $(grep -c . <<<"$schema") columns, indexes and constraints, and the same migration history."
    fi
  done
  summary "Smoke test (read-only root filesystem, tmpfs /tmp, no capabilities): migrated an empty PostgreSQL database ($tables tables, $(grep -c . <<<"$history") migrations), exit code 0; a second run exited with 0 and changed neither the schema nor the migration history."
}

# A context API needs its database migrated before it starts: Wolverine checks its message store at start-up and the
# migrator, not the API, creates it (AutoCreate.None). The smoke test therefore builds the context's migrator image when
# it is not in the local engine yet (the images workflow builds one image per job), migrates a throwaway database with
# it, and starts the API on that database. Sets $migrated_connection and $smoke_network.
migrate_for_context_api() {
  local migrator_image database postgres connection status=0
  migrator_image="carebridge-$name-migrator:$tag"
  if ! docker image inspect "$migrator_image" >/dev/null 2>&1; then
    echo "Building $migrator_image, which migrates the database the API starts on..."
    # Not this job's image: its outputs and summary stay the API's.
    env -u GITHUB_OUTPUT -u GITHUB_STEP_SUMMARY "$0" build "$name-migrator"
  fi
  database="$(printf '%s' "$name" | tr '-' '_')"
  start_postgres "$database"
  smoke_containers+=("carebridge-smoke-$name-migrator-$$")
  docker run --name "carebridge-smoke-$name-migrator-$$" --network "$smoke_network" "${hardened[@]}" \
    --env "ConnectionStrings__$name-db=$connection" "$migrator_image" >/dev/null || status=$?
  [ "$status" -eq 0 ] || smoke_fail "the migrator exited with $status"
  echo "Migrated a throwaway database with $migrator_image."
  migrated_connection="$connection"
}

# An HTTP app: answers /health/live. The BFF starts without its database (the probes and the SPA do not need it) and
# also serves the SPA with the strict Content-Security-Policy. A context API starts on a database its migrator has
# migrated, with placeholder broker and identity settings that are never used: /health/live needs neither. The device
# simulator starts with placeholder client credentials and an unreachable monitoring API: it keeps retrying its batches
# while its probes answer.
smoke_http() {
  local container port body headers code migrated_connection=""
  container="carebridge-smoke-$name-$$"
  local env network=()
  if [ -n "$(project_of "$name-migrator")" ] && [ "$name" != bff ]; then
    migrate_for_context_api
    network=(--network "$smoke_network")
    env=(
      --env "ConnectionStrings__$name-db=$migrated_connection"
      # The emulator form of a Service Bus connection string, pointing nowhere. The context publishes through the
      # outbox, so nothing connects to it until a message is sent.
      --env "ConnectionStrings__messaging=Endpoint=sb://127.0.0.1:1;SharedAccessKeyName=smoke;SharedAccessKey=smoke-test-placeholder;UseDevelopmentEmulator=true"
      # A context API refuses to start without its trust settings (ADR-018 §3). Placeholders, never used: nothing in
      # this test sends a token.
      --env "CareBridge__Security__Authority=https://login.invalid/realms/carebridge"
      --env "CareBridge__Security__Audience=carebridge-$name"
      --env "CareBridge__Security__AuthorizedParty=carebridge-bff"
      --env "Messaging__Durability=Solo"
    )
  else
    env=(
      # No database: an unreachable address, a 1-second timeout and no EF Core retries, so start-up does not wait.
      --env "ConnectionStrings__$name-db=Host=127.0.0.1;Port=1;Database=smoke;Username=smoke;Timeout=1"
      --env "Aspire__Npgsql__EntityFrameworkCore__PostgreSQL__DisableRetry=true"
    )
  fi
  if [ "$name" = bff ]; then
    # The BFF refuses to start without an authority and client credentials (ADR-018 §3). Placeholders, never used:
    # nothing in this test signs in.
    env+=(--env "Bff__Authority=https://login.invalid/realms/carebridge" --env "Bff__ClientSecret=smoke-test-placeholder")
  fi
  if [ "$name" = device-simulator ]; then
    # The simulator refuses to start without its client credentials and a monitoring address (#73). Placeholders: the
    # token request fails and the batches wait for a retry, which /health/live does not depend on.
    env+=(
      --env "CareBridge__ClientCredentials__Authority=https://login.invalid/realms/carebridge"
      --env "CareBridge__ClientCredentials__ClientId=carebridge-device-simulator"
      --env "CareBridge__ClientCredentials__ClientSecret=smoke-test-placeholder"
      --env "DeviceSimulator__MonitoringBaseAddress=http://127.0.0.1:1"
    )
  fi
  if [ "$name" = notifications ]; then
    # The notifications API refuses to start without its e-mail server (#80). A placeholder SMTP address: nothing
    # connects to it until an alert is notified by e-mail.
    env+=(--env "ConnectionStrings__mailpit=Endpoint=smtp://127.0.0.1:1")
  fi

  smoke_containers+=("$container")
  echo "Starting $image on a read-only root filesystem..."
  docker run --detach --name "$container" "${network[@]+"${network[@]}"}" "${hardened[@]}" --publish 127.0.0.1::8080 "${env[@]}" "$image" >/dev/null
  port="$(docker port "$container" 8080/tcp | head -n 1 | sed 's/.*://')"

  local attempt
  code=000
  for attempt in $(seq 1 60); do
    code="$(curl --silent --output /dev/null --write-out '%{http_code}' "http://127.0.0.1:$port/health/live" || true)"
    [ "$code" = 200 ] && break
    if [ "$(docker inspect --format '{{.State.Running}}' "$container")" != true ]; then
      smoke_fail "the container stopped"
    fi
    sleep 1
  done
  [ "$code" = 200 ] || smoke_fail "/health/live answered $code after $attempt attempts"
  echo "/health/live: 200 (after $attempt attempts)"

  if has_spa "$project"; then
    headers="$(mktemp)"
    body="$(curl --silent --show-error --fail --dump-header "$headers" "http://127.0.0.1:$port/")" \
      || smoke_fail "GET / failed"
    grep -qi '^content-security-policy: default-src .self.; script-src .self.;' "$headers" \
      || smoke_fail "GET / has no strict Content-Security-Policy: $(cat "$headers")"
    grep -qi '^content-type: text/html' "$headers" || smoke_fail "GET / is not HTML"
    printf '%s' "$body" | grep -q '<div id="root">' || smoke_fail "GET / is not the SPA's index.html"
    local asset
    asset="$(printf '%s' "$body" | grep -o '/assets/[A-Za-z0-9._-]*\.js' | head -n 1)"
    [ -n "$asset" ] || smoke_fail "index.html references no script under /assets"
    curl --silent --show-error --fail --dump-header "$headers" --output /dev/null "http://127.0.0.1:$port$asset" \
      || smoke_fail "GET $asset failed"
    grep -qi '^cache-control: public, max-age=31536000, immutable' "$headers" \
      || smoke_fail "$asset is not served as immutable"
    curl --silent --show-error --fail --output /dev/null "http://127.0.0.1:$port/patients/123" \
      || smoke_fail "a client-side route does not fall back to index.html"
    rm -f "$headers"
    echo "GET /: the SPA's index.html with the strict Content-Security-Policy; $asset immutable; client routes fall back."
    summary "Smoke test (read-only root filesystem, tmpfs /tmp, no capabilities): \`/health/live\` 200, \`/\` serves the SPA with the strict CSP, hashed assets immutable, client routes fall back to \`index.html\`."
  else
    summary "Smoke test (read-only root filesystem, tmpfs /tmp, no capabilities): \`/health/live\` 200."
  fi
}

# The demo reset (#99, tools/SyntheticData), a job that needs every context API, database and identity provider to do
# its work: its '--plan' mode builds the deterministic dataset in memory, prints its summary and exits with 0 without
# connecting to anything. That proves the image starts on a read-only root filesystem and the generator runs in it.
smoke_plan() {
  local container output
  container="carebridge-smoke-$name-$$"
  smoke_containers+=("$container")
  echo "Running $image --plan on a read-only root filesystem..."
  docker run --name "$container" "${hardened[@]}" "$image" --plan >/dev/null 2>&1 || smoke_fail "--plan did not exit with 0"
  output="$(docker logs "$container" 2>&1)"
  printf '%s\n' "$output"
  printf '%s' "$output" | grep -q -E '^Seed [0-9]+, [0-9]{4}-[0-9]{2}-[0-9]{2}: [0-9]+ cases, ' \
    || smoke_fail "--plan printed no dataset summary"
  summary "Smoke test (read-only root filesystem, tmpfs /tmp, no capabilities): \`--plan\` builds the synthetic dataset and exits with 0."
}

cmd_smoke() {
  resolve
  require docker "Install Docker and start it."
  require curl "Install curl."
  docker image inspect "$image" >/dev/null 2>&1 || {
    echo "$image is not in the local Docker engine. Run '$0 build $name' first." >&2
    exit 2
  }
  trap smoke_cleanup EXIT
  case "$name" in
    *-migrator) smoke_migrator ;;
    demo-reset) smoke_plan ;;
    *) smoke_http ;;
  esac
}

cmd_sbom() {
  resolve
  require syft "Install the Syft version pinned in .github/actions/install-syft."
  [ -f "$archive" ] || {
    echo "$archive does not exist. Run '$0 build $name' first." >&2
    exit 2
  }
  local sbom="$out_dir/$name.spdx.json" packages
  SYFT_CHECK_FOR_APP_UPDATE=false syft scan "docker-archive:$archive" \
    --source-name "carebridge-$name" --source-version "$tag" \
    --output "spdx-json=$sbom"
  packages="$(python3 -I -c 'import json,sys; print(len(json.load(open(sys.argv[1]))["packages"]))' "$sbom")"
  echo "SBOM: $sbom (SPDX JSON, $packages packages)"
  summary "SBOM: SPDX JSON with $packages packages (Syft $(syft version 2>/dev/null | sed -n 's/^Version: *//p'))."
  if [ -n "${GITHUB_OUTPUT:-}" ]; then
    echo "sbom=$sbom" >>"$GITHUB_OUTPUT"
  fi
}

cmd_clean() {
  resolve
  docker image rm "$image" >/dev/null 2>&1 || true
  rm -f "$archive" "$out_dir/$name.spdx.json"
}

case "$command" in
  list) cmd_list ;;
  build) cmd_build ;;
  smoke) cmd_smoke ;;
  sbom) cmd_sbom ;;
  clean) cmd_clean ;;
  *) usage ;;
esac
