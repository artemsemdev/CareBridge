# Container Images

**Document type:** Deployment reference
**Status:** Living document. Images are built, scanned and smoke-tested on every pull request; the push to GHCR and the attestations run on `master` only (see [Verified only on `master`](#verified-only-on-master)).
**Last updated:** 2026-12-06
**Related:** [#58](https://github.com/artemsemdev/CareBridge/issues/58), [ADR-017](../decisions/017-azure-container-apps-hosting.md) (hosting), [CI/CD pipeline](ci-cd.md), [Azure landing zone](azure.md)

---

Every deployable v2 project is a container image: small, non-root, read-only-root compatible and traceable to the
commit and workflow run that built it. The images are built with **.NET SDK container publishing**
(`dotnet publish -t:PublishContainer`): there is no Dockerfile. GitHub Actions builds them on every pull request,
scans them and checks them, and on `master` pushes them to **GitHub Container Registry (GHCR)** with a signed **SLSA
build provenance** attestation and a signed **SPDX SBOM** attestation.

## The images

| Image | Project | Base image | User | Compressed | On disk |
|---|---|---|---|---|---|
| `ghcr.io/artemsemdev/carebridge-bff` | `src/Bff/CareBridge.Bff` (with the SPA in `wwwroot`) | `mcr.microsoft.com/dotnet/aspnet:11.0-resolute-chiseled` | `1654` | 63.8 MB | 140.9 MB |
| `ghcr.io/artemsemdev/carebridge-bff-migrator` | `src/Bff/CareBridge.Bff.Migrator` | `mcr.microsoft.com/dotnet/aspnet:11.0-resolute-chiseled` | `1654` | 63.6 MB | 140.4 MB |
| `ghcr.io/artemsemdev/carebridge-device-simulator` | `tools/DeviceSimulator` (#73) | `mcr.microsoft.com/dotnet/aspnet:11.0-resolute-chiseled` | `1654` | 56.6 MB (arm64, local build) | 138.9 MB (arm64) |

The context images (`carebridge-care-management`, `carebridge-monitoring`, `carebridge-coordination`,
`carebridge-notifications`, `carebridge-audit`, `carebridge-insights` and their migrators) follow the same pattern
([How a context gets its images](#how-a-context-gets-its-images)). The device simulator's image is a demo tool: it is
built, scanned and pushed to GHCR like the others, but the AppHost does not publish it and nothing deploys it to Azure.
The synthetic data generator's image, `carebridge-demo-reset` (`tools/SyntheticData`, #99), is built the same way; the
AppHost publishes it as the manually triggered Container Apps job `demo-reset` ([Demo reset](azure.md#demo-reset)).

Sizes are for `linux/amd64`, the platform CI builds and Azure Container Apps runs, measured on 2026-12-02. "Compressed"
is the sum of the image's gzip-compressed layers: what the registry stores and what a node downloads. "On disk" is
`docker image inspect --format '{{.Size}}'`, the unpacked size. The base image alone is 128.5 MB on disk (amd64); the
BFF adds 12.4 MB, of which 0.7 MB is the SPA. Each image job writes the current numbers to its job summary.

Tags: `sha-<first 7 characters of the commit>` (immutable by convention) and `master` (moves with every push). Deploy
and verify by **digest**, which the publish job prints in its summary.

## How an image is built

[`Directory.Build.targets`](../../Directory.Build.targets) turns every project that declares
`<CareBridgeImageName>` into an image; `container-images.sh list` looks under `src/` and `tools/`. The name is the project's resource name in the AppHost, so the image of resource
`bff` is `carebridge-bff`.

| Setting | Value | Why |
|---|---|---|
| Base image | `ContainerFamily=resolute-chiseled`: `aspnet:11.0-resolute-chiseled` for both images | .NET 11's images are Ubuntu 26.04 ("resolute"); there is no `11.0-noble-chiseled`. Chiseled images contain only the runtime's dependencies: no shell, no package manager. The SDK picks `aspnet`, `runtime` or `runtime-deps` from the project's framework references; the migrators reference their API and therefore ASP.NET Core. |
| No `-extra` variant | | `InvariantGlobalization=true` (Directory.Build.props) and nothing calls `TimeZoneInfo.FindSystemTimeZoneById`; Npgsql converts `timestamptz` to UTC without the time zone database. The `-extra` images add ICU and tzdata. |
| User | `ContainerUser=1654` | The chiseled images' `app` user. Set explicitly, so a change of base image cannot make an image run as root, and numeric, so Kubernetes can enforce `runAsNonRoot` ([Helm chart](kubernetes.md#security-context)). |
| Labels | `org.opencontainers.image.source`, `.revision`, `.version`, `.licenses`, `.title`, `.description`, `.authors`, `.url`, `.documentation`, `.base.name`, `.base.digest`, `.created` | `source` and `revision` come from Source Link (`PublishRepositoryUrl=true`); GHCR uses `source` to link the package to the repository. `version` is the current release in `.release-please-manifest.json`. |
| Tags | `ContainerImageTags` | `dev` by default; the CI script passes `sha-<commit>`, and `aspire deploy` passes its own tag. |
| Platform | `linux-x64` | Azure Container Apps runs amd64 only. An arm64 image would double the build, scan and SBOM work for no deployment target; `CAREBRIDGE_IMAGE_RID=linux-arm64` builds a native image on Apple silicon for local checks. |
| Framework-dependent, untrimmed | `UseAppHost=false`, no `RuntimeIdentifier` | The publish stays portable, so the restore stays the locked, runtime-less one of the lock files. See [Size](#size). |

[`scripts/ci/container-images.sh`](../../scripts/ci/container-images.sh) wraps the build and the checks; run it locally
exactly as CI does:

```bash
cd src/Frontend && pnpm install --frozen-lockfile && pnpm build && cd -   # only the BFF image needs the SPA
scripts/ci/container-images.sh list               # the images, as JSON
scripts/ci/container-images.sh build bff          # build, then the size, user and label checks
scripts/ci/container-images.sh smoke bff          # run it on a read-only root filesystem and probe it
scripts/ci/container-images.sh sbom bff           # SPDX JSON SBOM (needs syft)
trivy image --scanners vuln,secret --ignore-unfixed carebridge-bff:sha-<commit>   # from the repository root
scripts/ci/container-images.sh clean bff
```

The image is written to `artifacts/images/<name>.tar` (a Docker archive with compressed layers, as the SDK writes it)
and loaded into the local Docker engine as `carebridge-<name>:sha-<commit>`.

### The SPA in the BFF image

The SPA is built once, outside MSBuild: the image job runs `pnpm install --frozen-lockfile` and `pnpm build` in
`src/Frontend` (the pnpm version pinned in `package.json`), then the build script passes
`-p:CareBridgeSpaDist=<path of src/Frontend/dist>`. The BFF project's `CareBridgeAddSpaToPublish` target adds every
file of `dist` to the publish output under `wwwroot`, which is `Bff:Spa:RootPath`, so `PublishContainer` puts them in
the image. The target fails the build if `dist/index.html` is missing. Without the property (`dotnet build`,
`dotnet test`, `aspire run`), nothing changes and pnpm never runs.

`aspire publish` and `aspire deploy` get the same files another way: the AppHost's
`bff.PublishWithContainerFiles(web, "./wwwroot")` makes Aspire build the `web` resource (`pnpm build` in a Node
container) and add a layer `COPY /app/dist /app/./wwwroot` on top of the BFF image it published with the SDK. The CI
script does not pass `CareBridgeSpaDist` to Aspire, so the SPA is built once on either path.

The smoke test checks the result in the running image: `GET /` returns the SPA's `index.html` with the strict
`Content-Security-Policy` (`default-src 'self'; script-src 'self'; ...`), a hashed asset under `/assets` is
`Cache-Control: public, max-age=31536000, immutable`, and a client-side route such as `/patients/123` falls back to
`index.html`.

### Same image as `aspire deploy`

Aspire 17 builds a project's image with the same `dotnet publish -t:PublishContainer`, passing only the repository,
the tag and the runtime identifier; every setting above comes from `Directory.Build.targets` and applies to both. A
local `aspire do build -e dev` (which builds the images without deploying) produced a `bff` image with the same base
image, user `1654`, labels, entry point (`dotnet /app/CareBridge.Bff.dll`) and size (141.0 MB on disk) as
`container-images.sh build bff`. The file lists differ in two places, neither of which matters at run time: Aspire's
image also holds the unused native launcher `CareBridge.Bff` (the CI script sets `UseAppHost=false`), and the SPA's
CSS bundle had a different hash, because Tailwind scans the source files present in Aspire's Docker build context
(the JavaScript bundle was byte-identical).

## Size

The issue's budget is **under 120 MB per image**. CI enforces it on the **compressed** size, what a registry stores
and a node pulls: both images are about 64 MB. On disk they are about 141 MB, and no framework-dependent .NET 11 image
can be under 120 MB there: `aspnet:11.0-resolute-chiseled` is 128.5 MB on its own (amd64; the `-composite` variant
128.1 MB).

Trimming was measured and rejected. A self-contained, `TrimMode=partial` BFF image on `runtime-deps` was 66.6 MB on
disk, but the trimmer reported more than 30 `IL2026` warnings (ASP.NET Core MVC, which the BFF's dependencies pull in,
`System.Text.Json` and expression trees), each a reflection path that can fail at run time. EF Core, YARP and the OIDC
handler are not trim-safe either, and the context APIs compile Wolverine handlers with Roslyn at run time against the
framework assemblies, which trimming removes. The size gate (`CAREBRIDGE_IMAGE_SIZE_LIMIT_MB`, default 120) can only be
met by keeping images framework-dependent and untrimmed.

## Non-root and read-only root filesystem

- **Non-root.** Every image runs as UID `1654`; the build fails if `Config.User` is empty, `root` or `0`. The chiseled
  images have no shell, `su` or `sudo`, so there is nothing to escalate with.
- **Read-only root filesystem.** The apps write nothing outside `/tmp`: Data Protection keys and sessions are in the
  BFF's database, logs go to stdout and OpenTelemetry, and Wolverine's dynamic code generation (contexts) compiles in
  memory. The .NET runtime's diagnostics IPC socket goes to `/tmp`. The smoke test runs each image with
  `--read-only --tmpfs /tmp:rw,noexec,nosuid,size=64m --cap-drop ALL --security-opt no-new-privileges`:
  - `bff`: starts without its database (an unreachable address, no EF Core retries), answers `/health/live` with
    `200` and serves the SPA as described above. `/health/ready` needs the database and is not probed.
  - `device-simulator`: starts with placeholder client credentials (an `https://login.invalid` authority) and an
    unreachable monitoring address, and answers `/health/live` with `200` while its batches wait for a retry.
  - `demo-reset`: a job that needs every context API, database and the identity provider, so the smoke test runs it
    with `--plan`, which builds the synthetic dataset in memory, prints its summary and exits with `0` without
    connecting to anything.
  - `bff-migrator`: runs the way its Container Apps job runs before a deployment (#59), with only
    `ConnectionStrings__bff-db`, against an empty `postgres:18` container with a password generated for the run. It
    must exit with `0` and leave its tables (3) and the EF Core migration history behind. It then runs a second time
    against the migrated database, as every later deployment does: it must exit with `0` again and change neither the
    schema (every column, index and constraint) nor `__EFMigrationsHistory`.
- Azure Container Apps has no read-only root filesystem setting; the property matters for the Helm chart
  ([`readOnlyRootFilesystem: true`](kubernetes.md#security-context)) and keeps the images honest about where they write.

## The images workflow

[`.github/workflows/images.yml`](../../.github/workflows/images.yml) runs on every pull request, every push to
`master` and manual dispatch. It has no path filter, so the required check reports on every pull request.

```mermaid
graph LR
    L[image-list] --> I1["image (bff)"]
    L --> I2["image (bff-migrator)"]
    I1 --> G[images]
    I2 --> G
    G -->|master only| P1["publish (bff)"]
    G -->|master only| P2["publish (bff-migrator)"]
```

| Job | What it does | Permissions |
|---|---|---|
| `image-list` | `container-images.sh list`: one matrix entry per project with `<CareBridgeImageName>` | `contents: read` |
| `image (<name>)` | For the BFF, `pnpm build`. Then `build` (linux/amd64; size, user and label gates), `smoke`, the Trivy image scan, the SBOM with Syft, and uploads `sbom-<name>` (90 days). On `master` it also uploads the image archive for the publish job (1 day). | `contents: read`, `security-events: write` (SARIF) |
| `images` | **The required check.** Passes only if `image-list` and every `image (<name>)` job succeeded, so its name stays stable as images are added. | none |
| `publish (<name>)` | `master` only (a push, or a manual run on `master`): loads the archive the image job scanned, pushes it to `ghcr.io/<owner>/carebridge-<name>` as `sha-<commit>` and `master`, attests the build provenance and the SBOM for the pushed digest with `actions/attest` (both pushed to the registry next to the image), and verifies both with `gh attestation verify`. It checks out nothing and runs no repository code. | `contents: read`, `packages: write`, `id-token: write`, `attestations: write` |

Pull requests never push and never get a write permission other than `security-events: write`, which only uploads the
Trivy SARIF report (skipped for pull requests from forks, whose token is read-only; the gate still applies).

**Gates of `image (<name>)`:**

| Gate | Fails on |
|---|---|
| Size | Compressed layers of 120 MB or more |
| User | No user, `root` or `0` |
| Labels | Missing `org.opencontainers.image.source` or `.revision` |
| Smoke test | The app does not start, answer `/health/live` or serve the SPA (BFF), or the migrator does not exit with `0`, creates no schema or migration history, or changes anything on a second run, on a read-only root filesystem |
| Trivy | A **CRITICAL** vulnerability with a fixed version, or a secret in the image. **HIGH** findings are reported in the job summary and the Security tab (category `trivy-image-<name>`) without failing. Vulnerabilities without a fixed version are left out (`--ignore-unfixed`): no change in this repository can fix them. |

**Trivy** is the binary pinned in [`install-trivy`](../../.github/actions/install-trivy/action.yml) (v0.76.2, the same
as the filesystem scan), run through [`trivy-image-scan`](../../.github/actions/trivy-image-scan/action.yml) with
`fail-severity: CRITICAL`. On 2026-12-02 both images had no fixable vulnerability of any severity and no secret; the
36 vulnerabilities Trivy lists without `--ignore-unfixed` are all MEDIUM, in Ubuntu 26.04 packages of the base image,
with no fix released.

### Syft pin

The SBOM is SPDX 2.3 JSON, written by [Syft](https://github.com/anchore/syft) from the image archive
(`syft scan docker-archive:<name>.tar`): the Ubuntu packages of the base image and the NuGet packages of the app and the
runtime (66 packages for the BFF, 139 for the migrator, whose `deps.json` lists the ASP.NET Core packages its API
references). Syft is installed by [`install-syft`](../../.github/actions/install-syft/action.yml) as a release binary
pinned by version and SHA-256, not through `anchore/sbom-action`: the action is not compromised, but it runs
third-party JavaScript that downloads Syft at run time without a checksum committed here.

The pinned release is **v1.57.2** (2026-11-16). It is outside every Syft advisory (GHSA-jp7v-3587-2956, fixed in
0.70.0; GHSA-rjcw-vg7j-m9rc, fixed in 1.42.3; GHSA-mw2c-m758-9v5q, fixed in 1.52.0). Its GitHub release is immutable,
the SHA-256 of `syft_1.57.2_linux_amd64.tar.gz` (`ad92bd3e…706b`) matches the asset digest from the GitHub API and
`syft_1.57.2_checksums.txt`, and that file's Sigstore bundle verifies against
`https://github.com/anchore/syft/.github/workflows/release.yaml@refs/heads/main`. To update the pin (Dependabot
cannot):

1. Pick an immutable release that no advisory affects: `gh api repos/anchore/syft/security-advisories`.
2. Compare the archive's SHA-256 with `syft_<version>_checksums.txt` and with the asset `digest` from
   `gh api repos/anchore/syft/releases/tags/v<version>`.
3. Verify the checksums file's bundle: `cosign verify-blob --bundle syft_<version>_checksums.txt.sigstore.json
   --certificate-identity-regexp '^https://github\.com/anchore/syft/' --certificate-oidc-issuer
   https://token.actions.githubusercontent.com syft_<version>_checksums.txt`.
4. Change the version and the checksum in `install-syft` together.

## Verifying an image

The attestations are signed with a short-lived Sigstore certificate issued to the `images.yml` workflow run (public
repository: the public-good Sigstore instance) and stored in GitHub's attestations API and, as OCI referrers, in GHCR
next to the image. Verify by digest; a tag can move.

```bash
digest=$(docker buildx imagetools inspect ghcr.io/artemsemdev/carebridge-bff:master --format '{{json .Manifest}}' | jq -r .digest)

# Build provenance (SLSA v1): built by this repository's images workflow, from which commit and run.
gh attestation verify oci://ghcr.io/artemsemdev/carebridge-bff@$digest --owner artemsemdev

# Stricter: signed by the images workflow of this repository, from master.
gh attestation verify oci://ghcr.io/artemsemdev/carebridge-bff@$digest --repo artemsemdev/CareBridge \
  --signer-workflow artemsemdev/CareBridge/.github/workflows/images.yml --source-ref refs/heads/master

# The SBOM attestation.
gh attestation verify oci://ghcr.io/artemsemdev/carebridge-bff@$digest --owner artemsemdev \
  --predicate-type https://spdx.dev/Document/v2.3
```

A tag works too (`oci://ghcr.io/artemsemdev/carebridge-bff:sha-<commit>`); `gh` resolves it to its digest first.
Every CareBridge package is public, so pulling and verifying needs no `docker login`.

### Getting the SBOM

- **From the attestation** (any published image, verified on the way):

  ```bash
  gh attestation verify oci://ghcr.io/artemsemdev/carebridge-bff@$digest --owner artemsemdev \
    --predicate-type https://spdx.dev/Document/v2.3 --format json \
    --jq '.[0].verificationResult.statement.predicate' > carebridge-bff.spdx.json
  ```

- **From the workflow run** (pull requests too, kept 90 days): the `sbom-<name>` artifact of the `image (<name>)` job,
  for example `gh run download <run-id> --repo artemsemdev/CareBridge --name sbom-bff`.
- **Locally:** `scripts/ci/container-images.sh sbom <name>` writes `artifacts/images/<name>.spdx.json`.

## How a context gets its images

A context's API and migrator declare their image names, which the context template
([`templates/carebridge-context`](../../templates/carebridge-context)) already fills in with the context's kebab-case
name:

```xml
<!-- src/Contexts/CareManagement/CareManagement.Api/CareManagement.Api.csproj -->
<CareBridgeImageName>care-management</CareBridgeImageName>
<!-- src/Contexts/CareManagement/CareManagement.Migrator/CareManagement.Migrator.csproj -->
<CareBridgeImageName>care-management-migrator</CareBridgeImageName>
```

That is the only entry. `Directory.Build.targets` applies the base image, user and labels, `container-images.sh list`
finds the projects, and `images.yml` builds, checks, scans, describes and publishes `carebridge-care-management` and
`carebridge-care-management-migrator` with no workflow change, `carebridge-monitoring` and
`carebridge-monitoring-migrator` since #69, `carebridge-coordination` and `carebridge-coordination-migrator` since
#77, `carebridge-notifications` and `carebridge-notifications-migrator` since #80, `carebridge-audit` and
`carebridge-audit-migrator` since #84, and `carebridge-insights` and `carebridge-insights-migrator` since #86. The
`images` check keeps its name.

The smoke test of a migrator works for any context: it gets `ConnectionStrings__<context>-db` and an empty database.
The smoke test of the BFF starts it with an unreachable database and probes `/health/live`. A context API cannot start
that way: Wolverine checks its message store at start-up, and only the migrator creates it. So `smoke_http` recognizes
a context API by its `<name>-migrator` sibling, builds that image when the job has not (one image per job), migrates a
throwaway PostgreSQL database with it, and starts the API on that database with placeholder Service Bus and identity
settings (`CareBridge__Security__*`), which `/health/live` never uses. Care Management (#63) is the first context
this runs for, Monitoring (#69) the second, Coordination (#77) the third. Notifications (#80) also gets a
placeholder SMTP server (`ConnectionStrings__mailpit`), without which it does not start; nothing connects to it.
Audit (#84) needs nothing extra: without a runtime password its migrator creates no runtime login, and the API starts as
the database owner, which its `audit-append-only` health check reports as Degraded (readiness, not `/health/live`).

A tool gets an image the same way: the device simulator (#73) sets `<CareBridgeImageName>device-simulator</CareBridgeImageName>`
in `tools/DeviceSimulator/CareBridge.DeviceSimulator.csproj`, and `images.yml` builds, smoke-tests, scans and publishes
`carebridge-device-simulator` with no workflow change, because the image list is computed by `container-images.sh list`.
Its smoke test needs placeholder client credentials, which `smoke_http` passes for that name. The demo reset (#99,
`tools/SyntheticData`) sets `<CareBridgeImageName>demo-reset</CareBridgeImageName>`; its smoke test is `smoke_plan`.

## Azure Container Registry (#59)

This change pushes to GHCR only: there is no Azure subscription yet (ADR-017; [Azure landing zone](azure.md)).
Azure Container Apps pulls from the environment's own registry, `cb<env>cr<suffix>.azurecr.io` (`aca-acr` in
`infra/azure`), with its managed identity (`AcrPull`, no admin user). How #59 gets the images there:

- **What `aspire deploy` does.** Its pipeline has a `build-<resource>` step per project (the SDK container build
  described above; for the BFF also the `web` image and the `COPY` layer), `login-to-acr-aca-acr` (a registry token for
  the signed-in Azure identity, the same exchange as `az acr login`), and `push-<resource>`, then points each container
  app's `<resource>_containerimage` parameter at the pushed image. In CI the identity is the GitHub Environment's
  federated credential (`azure/login` with OIDC, ADR-017), which needs `AcrPush` on the registry; its Owner role on the
  resource group includes it. `aspire do build -e dev` and `aspire do push` run these steps on their own.
- **The catch: two builds.** Left as it is, `aspire deploy` builds every image a second time. The ACR image would have
  the same content but a different digest from the GHCR image that was scanned, smoke-tested and attested.
- **Recommendation for #59: promote, do not rebuild.** The deploy job takes the digest that `images.yml` published for
  the commit, verifies it (`gh attestation verify oci://ghcr.io/artemsemdev/carebridge-<name>@<digest> --repo
  artemsemdev/CareBridge --signer-workflow artemsemdev/CareBridge/.github/workflows/images.yml`), and copies it into
  ACR with `az acr import --name <registry> --source ghcr.io/artemsemdev/carebridge-<name>@<digest> --image
  carebridge-<name>:sha-<commit>` (a server-side copy that keeps the digest). Because GitHub's attestations are looked
  up by digest, the same `gh attestation verify` then works against the ACR reference. The AppHost then has to deploy
  that image instead of building one: in publish mode, give the project resources a prebuilt image reference (Aspire
  17 treats a resource with a prebuilt image as a final artifact and skips its build), or run the provisioning steps
  with `aspire do` and update the container apps' images separately. Choosing between the two is part of #59.
- **Fallback:** let `aspire deploy` build and push, and scan the ACR image with the same Trivy gate before the new
  revision gets traffic. Simpler, but the attested image is not the one that runs.

**What #59 does: `aspire deploy` builds and pushes (the fallback), for now.** In Aspire 17 every project resource
requires an image build (`RequiresImageBuild` is true for projects), and each container app's provisioning step depends
on its `push-<resource>` step. Deploying a promoted digest instead would mean replacing the projects with container
resources in publish mode, or rewriting the `build-`/`push-` steps with the pipeline configuration API; neither
could be checked without a subscription, and a mistake would deploy an image nobody built for that commit. So the
deploy job builds the images itself, from the same commit and with the same SDK container publishing settings as
`images.yml`, whose gates (size, non-root, smoke test, Trivy, SBOM) every pull request already passed. What is lost
until promotion lands: the image that runs has a different digest from the attested GHCR one, so `gh attestation
verify` does not apply to it, and the ACR image is not scanned again. Promotion stays the target (a #59 follow-up):
`az acr import` by digest plus one of the two AppHost changes above, verified on a real environment.

## Verified only on `master`

Pull requests cover the build, the gates, the smoke test, the scan and the SBOM. These parts run only after a merge:

- the push to `ghcr.io/artemsemdev/carebridge-<name>` with the workflow's `GITHUB_TOKEN`, and the first push creating
  the packages;
- the provenance and SBOM attestations (Sigstore signing with the workflow's OIDC token, upload to the attestations
  API and to GHCR);
- `gh attestation verify` against the pushed digest, which the publish job runs itself, so a green publish job is the
  acceptance check of #58;
- the package visibility: every package is public, so anyone can pull and verify it without signing in.
  `carebridge-bff` and `carebridge-bff-migrator` were made public once in the package settings. Packages pushed later
  by `images.yml` (`carebridge-care-management`, `carebridge-care-management-migrator`, `carebridge-monitoring`,
  `carebridge-monitoring-migrator`) are linked to the public repository and came out public without that step; check
  a new package (next: `carebridge-device-simulator`, #73) with an anonymous pull after its first push.
- the retention: the `cleanup (<name>)` jobs keep the 10 newest tagged images of each package (and `master`), with
  their attestations, and delete older versions, untagged leftovers and orphaned referrers
  ([`dataaxiom/ghcr-cleanup-action`](https://github.com/dataaxiom/ghcr-cleanup-action), pinned by SHA). Public
  packages are free to store; the retention keeps the registry tidy and any package that ends up private within the
  free GitHub Packages storage.
