# Local Development Guide

**Document type:** Developer onboarding (Getting Started)
**Last updated:** 2026-12-02
**Verified on:** macOS 27 (Apple Silicon) and Linux (Ubuntu 24.04 arm64 in the dev container); see the [verification record](#verification-record).

CareBridge runs locally with one command: `aspire run`. The [Aspire](https://aspire.dev) AppHost in `src/AppHost/CareBridge.AppHost` starts the containers, the v0.6 services, the database migrations and both React SPAs (v2 and legacy) in the right order, wires their configuration, and opens a dashboard with logs, traces, metrics and health for every resource. No `.env` file, no Docker Compose and no extra terminals are needed.

There are two ways to get a working environment:

- **On your machine:** install the [prerequisites for your OS](#1-prerequisites), [clone and enable the hooks](#2-clone-and-enable-the-git-hooks), then [`aspire run`](#3-run-everything).
- **In a dev container:** open the repository in [GitHub Codespaces or a local dev container](#dev-container-and-github-codespaces). Everything is preinstalled; run `aspire run`.

---

## Quick start

```bash
git clone https://github.com/artemsemdev/CareBridge.git
cd CareBridge
lefthook install        # git hooks: secrets, format, lint, commit messages
aspire run              # whole stack + dashboard; Ctrl+C to stop
```

Tests (stop `aspire run` first; the smoke test starts its own copy of the stack):

```bash
dotnet test CareBridge.slnx --filter "FullyQualifiedName!~CareBridge.AppHost.Tests"   # unit + architecture tests, no Docker
dotnet test CareBridge.slnx                                                          # everything, incl. the AppHost smoke test
```

---

## 1. Prerequisites

| Tool | Version | Purpose |
|---|---|---|
| .NET SDK | 11.0.100+ (pinned in `global.json`, `rollForward: latestFeature`) | Builds the AppHost and the services |
| Aspire CLI | 17.x | `aspire run`, `aspire describe`, `aspire logs`, `aspire stop` |
| Docker Desktop (or another OCI runtime) | Latest | Runs PostgreSQL, the Service Bus emulator, Keycloak, Mailpit, SQL Server and RabbitMQ |
| Node.js + npm | LTS: 24.11+ or 26.13+ for the v2 SPA (`engines` in `src/Frontend/package.json`); the legacy SPA needs 20.19 or 22.12+ (Vite 8) | Both React SPAs (Vite dev server) |
| pnpm | The version pinned in `src/Frontend/package.json` (`packageManager`) | The v2 SPA's package manager. Install it with corepack: `npm install --global corepack && corepack enable pnpm` (Node.js 25 and later no longer bundle corepack) |
| Git | 2.40+ | |
| gitleaks | 8.x | Pre-commit secret scan |
| lefthook | 2.x | Runs the git hooks in `lefthook.yml` |

Machine resources: 4 CPU cores, **8 GB of memory for Docker** (6 GB is the minimum: PostgreSQL, Keycloak, the Service Bus emulator and its SQL Server or SQL Edge) and about 20 GB of free disk for the images, SDKs and packages. The first `aspire run` pulls about 4 GB of container images.

Install the Aspire CLI on any OS:

```bash
# macOS / Linux / WSL2
curl -sSL https://aspire.dev/install.sh | bash

# Windows (PowerShell)
irm https://aspire.dev/install.ps1 | iex

# Or as a .NET global tool
dotnet tool install --global Aspire.Cli --version 17.0.0
```

The script installs to `~/.aspire/bin` and adds it to your shell profile; open a new terminal and check it with `aspire --version`. If you cannot install the CLI, `dotnet run --project src/AppHost/CareBridge.AppHost` starts the same AppHost. Other install methods (Homebrew, WinGet, npm) are listed on [aspire.dev](https://aspire.dev/get-started/install-cli/).

### macOS (Apple Silicon and Intel)

With [Homebrew](https://brew.sh):

```bash
brew install --cask dotnet-sdk docker-desktop
brew install node gitleaks lefthook
npm install --global corepack && corepack enable pnpm
curl -sSL https://aspire.dev/install.sh | bash
```

Start Docker Desktop once and give it at least 8 GB of memory (Settings → Resources).

**Apple Silicon:** you do **not** need Rosetta. Microsoft's SQL Server image is amd64-only and crashes under QEMU, so on arm64 the AppHost automatically uses Azure SQL Edge instead; see [Apple Silicon (arm64)](#apple-silicon-arm64). If you have turned on Docker Desktop's *Use Rosetta for x86_64/amd64 emulation*, you can opt back in to SQL Server with `AppHost__UseAzureSqlEdge=false`.

**Mixed x64 and arm64 .NET installs:** if the Mac also has an x64 .NET (for example migrated from an Intel Mac), the AppHost can fail with an `incompatible architecture` error for `libhostfxr.dylib`. Set `DOTNET_ROOT` to the arm64 SDK folder; see [Troubleshooting](#troubleshooting).

**Port 5000:** the AirPlay Receiver listens on port 5000. Aspire usually still wins for `localhost` requests; if the gateway does not start, see [Troubleshooting](#troubleshooting).

### Windows (WSL2 and Docker Desktop)

Docker Desktop on Windows needs the **WSL 2 backend**. Enable WSL2 first, in an elevated PowerShell:

```powershell
wsl --install -d Ubuntu-24.04
winget install Docker.DockerDesktop
```

Then choose one of two setups:

- **WSL2 (recommended).** In Docker Desktop, turn on *Settings → Resources → WSL integration* for your Ubuntu distribution. Open the Ubuntu terminal and follow the [Linux](#linux) steps there, and clone into the Linux file system (for example `~/src/CareBridge`), not under `/mnt/c`: file access across the boundary is slow and breaks file watching. VS Code with the WSL extension opens the folder from Windows.
- **Native Windows.** Install the tools with WinGet:

  ```powershell
  winget install Microsoft.DotNet.SDK.11
  winget install OpenJS.NodeJS.LTS
  npm install --global corepack; corepack enable pnpm
  winget install Git.Git
  winget install Gitleaks.Gitleaks
  winget install evilmartians.lefthook
  irm https://aspire.dev/install.ps1 | iex
  ```

  The repository uses LF line endings (`.editorconfig`). Before cloning, stop Git from converting them to CRLF, or the pre-commit format check fails on every C# file you touch:

  ```powershell
  git config --global core.autocrlf input
  ```

  lefthook runs the hook scripts with the `sh` that comes with Git for Windows.

Give the WSL2 VM enough memory: Docker Desktop uses the WSL2 limit, which you can raise in `%UserProfile%\.wslconfig` (`[wsl2]` → `memory=8GB`).

### Linux

Ubuntu 24.04 and Debian; adapt the package commands for other distributions.

```bash
# .NET 11 SDK (or use your distribution's or Microsoft's packages)
curl -sSL https://dot.net/v1/dotnet-install.sh | bash -s -- --channel 11.0
echo 'export DOTNET_ROOT="$HOME/.dotnet"; export PATH="$HOME/.dotnet:$HOME/.dotnet/tools:$PATH"' >> ~/.bashrc

# Docker Engine: https://docs.docker.com/engine/install/ubuntu/ then run Docker without sudo
sudo usermod -aG docker "$USER"   # log out and back in

# Node.js LTS, e.g. with nvm (https://github.com/nvm-sh/nvm), and pnpm through corepack
nvm install --lts
npm install --global corepack && corepack enable pnpm

# Aspire CLI
curl -sSL https://aspire.dev/install.sh | bash
```

Install gitleaks and lefthook with [Homebrew on Linux](https://docs.brew.sh/Homebrew-on-Linux) (`brew install gitleaks lefthook`) or download the release binaries; `.devcontainer/Dockerfile` shows the pinned versions and SHA-256 checksums the dev container uses.

On **arm64 Linux** (for example an Ampere server, or the dev container on an Apple Silicon Mac) the AppHost uses Azure SQL Edge, as on Apple Silicon. On **amd64** it uses SQL Server 2022.

---

## 2. Clone and enable the git hooks

```bash
git clone https://github.com/artemsemdev/CareBridge.git
cd CareBridge
dotnet --version      # 11.0.1xx or later; global.json selects it
lefthook install      # once per clone
```

`lefthook install` writes the `pre-commit` and `commit-msg` hooks into `.git/hooks`; see [Git hooks](#git-hooks). The dev container runs it for you.

### NuGet lock files

Every project commits a `packages.lock.json` that pins its whole package graph, with content hashes (#172). A local `dotnet restore` or `dotnet build` uses the lock files and only rewrites one when its project's packages changed. After you add or update a package in `Directory.Packages.props`, run `dotnet restore CareBridge.slnx` and commit the changed lock files ([CONTRIBUTING.md](../../CONTRIBUTING.md#adding-or-updating-a-nuget-package)). CI restores in locked mode and fails with NU1004 when a lock file is out of date; `CI=true dotnet restore CareBridge.slnx` runs the same check locally. The dev container's `post-create.sh` restores with `--locked-mode` too. The lock files do not depend on the operating system, so a restore on macOS, Linux or Windows leaves `git status` clean.

---

## 3. Run everything

From the repository root (`aspire.config.json` points the CLI at the AppHost):

```bash
aspire run
```

The CLI builds the AppHost and prints the dashboard URL with a one-time login token:

```text
Dashboard:  https://localhost:17000/login?t=<token>
```

Open it to see every resource, its state, health, endpoints, console logs and telemetry. **The application itself is at https://localhost:7100** (`AppHost:BffUrl`): the BFF serves the v2 SPA there, the legacy UI under https://localhost:7100/legacy/, and signs you in with Keycloak ([Signing in](#signing-in-keycloak-and-the-demo-personas)). The first start pulls about 4 GB of container images and installs the packages of both SPAs (`pnpm install`, `npm install`), so it takes a few minutes; later starts take well under a minute.

Stop with `Ctrl+C` (or `aspire stop` from another terminal). Aspire removes the containers it started; named data volumes are kept.

Without a trusted ASP.NET Core development certificate, use the HTTP launch profile: `aspire run --launch-profile http` (dashboard on http://localhost:15000). Aspire offers to trust the certificate on first run; you can also run `dotnet dev-certs https --trust`. The BFF always listens on HTTPS with that certificate, whatever the launch profile: its session cookie is `__Host-` prefixed and `Secure`, which browsers accept over HTTPS only.

### Useful CLI commands

```bash
aspire describe                     # every resource with state, health and URLs
aspire wait bff                     # block until a resource is healthy
aspire logs coordination            # console logs of one resource
aspire resource coordination restart # restart one resource
aspire stop                         # stop the running AppHost
```

---

## What the AppHost starts

### v2 platform (rewrite plan §3.2)

| Resource | What it is | Notes |
|---|---|---|
| `postgres` | PostgreSQL 18 (`postgres:18`) | Data volume. The v2 bounded contexts add one database each. |
| `messaging` | Azure Service Bus emulator | ADR-016. Topics and subscriptions are declared in the AppHost as contexts are built. Uses its own SQL container, `messaging-mssql`. |
| `keycloak` | Keycloak 26 (local OIDC provider) | ADR-018. Imports the `carebridge` realm from `infra/keycloak/carebridge-realm.json` on every start: roles, the BFF client, the context audiences and the four demo personas ([below](#signing-in-keycloak-and-the-demo-personas)). Admin user `admin`, password in the parameters (below). |
| `mailpit` | Mailpit SMTP server and web inbox | The notification e-mails of `notifications` (#80): open its HTTP endpoint from the dashboard to read what Cora, Dr. Lee and Omar were sent. |
| `web` | The v2 React SPA (`src/Frontend`) on the Vite dev server | Installs its packages first with `pnpm install --frozen-lockfile` (`web-installer`). Open it through the BFF, https://localhost:7100, not on its own port; see [The v2 SPA](#the-v2-spa). |
| `bff` | The BFF (`src/Bff/CareBridge.Bff`, #49) on https://localhost:7100 | ADR-018 §1: the OIDC client of the realm, the server-side session (cookie `__Host-carebridge-session`), the YARP routes to the context APIs and the legacy gateway, and the SPA host. Fixed port: the realm's redirect URIs are built from `AppHost:BffUrl`. See [its README](../../src/Bff/CareBridge.Bff/README.md). |
| `bff-db`, `bff-migrator` | The BFF's database on `postgres`, and its migrator | The sessions and the Data Protection key ring. `bff-migrator` applies the migrations and exits with code 0; the BFF waits for it. |
| `care-management`, `care-management-db`, `care-management-migrator` | The Care Management context (#63): its API, its database on `postgres` and its migrator | Cases and care plans. The migrator applies the migrations, creates the outbox tables and seeds eight synthetic cases (`PT-900001` to `PT-900008`), then exits with code 0; the API waits for it. Call it through the BFF: `/api/care-management/v1/cases` ([its README](../../src/Contexts/CareManagement/README.md#api)). |
| `monitoring`, `monitoring-db`, `monitoring-migrator` | The Monitoring context (#69 to #72): its API, its database on `postgres` and its migrator | Observations, care-gap rules and alerts; since the monitoring cutover ([#76](https://github.com/artemsemdev/CareBridge/issues/76)) the only service that has them. The migrator applies the migrations, creates the outbox tables and seeds a synthetic week of home readings for three demo patients, then exits with code 0; the API waits for it. Call it through the BFF: `/api/monitoring/v1/observations`, `/api/monitoring/v1/alerts` ([its README](../../src/Contexts/Monitoring/README.md#api)). |
| `coordination`, `coordination-db`, `coordination-migrator` | The Coordination context (#77): its API, its database on `postgres` and its migrator | Care tasks: one follow-up task per alert monitoring raises (its subscription on `alert-raised`), tasks coordinators create, SLA due dates and assignment. The migrator applies the migrations and creates the outbox tables, seeds nothing and exits with code 0; the API waits for it. Call it through the BFF: `/api/coordination/v1/tasks` ([its README](../../src/Contexts/Coordination/README.md#api)). Since the coordination cutover ([#83](https://github.com/artemsemdev/CareBridge/issues/83)) the only service that has tasks and appointments. |
| `notifications`, `notifications-db`, `notifications-migrator` | The Notifications context (#80): its API, its database on `postgres` and its migrator | Turns monitoring's `alert-raised` and `alert-escalated` into in-app notifications and e-mails to Mailpit, by configured rules ([its README](../../src/Contexts/Notifications/README.md#routing)). The migrator applies the migrations and creates the outbox tables (no seed), then exits with code 0; the API waits for it and for Mailpit. Call it through the BFF: `/api/notifications/v1/notifications` ([its README](../../src/Contexts/Notifications/README.md#api)). |
| `audit`, `audit-db`, `audit-migrator` | The Audit context (#84): its API, its database on `postgres` and its migrator | The tamper-evident audit log: one record per integration event, from the `audit` subscription of every topic, on a SHA-256 hash chain ([docs/architecture/audit-log.md](../architecture/audit-log.md)). The migrator applies the migrations, creates the outbox tables and the append-only login `carebridge_audit_api` with the generated password `audit-db-runtime-password` (no seed), then exits with code 0; the API waits for it and connects as that login, which can only read and insert audit records. Call it through the BFF as Omar or Ava: `/api/audit/v1/audit-records`, and as Ava `/api/audit/v1/audit-records:verify` ([its README](../../src/Contexts/Audit/README.md#api)). |
| `insights`, `insights-db`, `insights-migrator` | The Insights context (#86): its API, its database on `postgres` and its migrator | The read side: it consumes every integration event through its own subscription `insights`, keeps each in an event archive and projects it into the dashboard, the case timelines and the chart data. The migrator applies the migrations, creates the inbox tables and rebuilds the projections from the archive when their version changed (or with `--rebuild-projections`), then exits with code 0; the API waits for it. Nothing is seeded: the dashboard fills as the other contexts publish. Call it through the BFF: `/api/insights/v1/insights/dashboard` ([its README](../../src/Contexts/Insights/README.md#api)). |
| `device-simulator` | The remote-monitoring device simulator (`tools/DeviceSimulator`, #73) | **Opt-in:** shown as *Not started*; press its Start button in the dashboard, or set `AppHost:StartDeviceSimulator=true`. Plays scripted scenarios for the demo patients (stable, deteriorating heart failure, missed readings) and posts their readings to `monitoring` directly, with its own client credentials token. See [its README](../../tools/DeviceSimulator/README.md) and [Demo data](demo-data.md). |

These ports are assigned by Aspire; read them from the dashboard or `aspire describe`.

Each v2 context adds its database, migrator and API with `AddCareBridgeContext`; see [Data access](data-access.md).

The AppHost also models the Azure landing zone (Container Apps, PostgreSQL Flexible Server, Service Bus, Key Vault,
monitoring, budget), but only for `aspire publish` and `aspire deploy`; `aspire run` never contacts Azure. See
[Azure landing zone](../deployment/azure.md).

### Legacy v0.6 stack (kept running until the legacy cutover, ADR-013)

| Resource | Port | Notes |
|---|---|---|
| `legacy-gateway` | 5000 | API gateway, now behind the BFF: the BFF routes the legacy API paths (`/api/dashboard` and the per-case `/api/cases/{caseId}/timeline` and `audit`) to it for signed-in users. `/api/audit` is the audit context's prefix since [#84](https://github.com/artemsemdev/CareBridge/issues/84), so the legacy audit log list is reachable on the gateway directly (port 5000) but no longer through the BFF. Cases and care plans (`/api/cases`, `/api/cases/{caseId}`, `/api/cases/{caseId}/care-plan`) are gone from it: the care-management context serves them under `/api/care-management` ([#68](https://github.com/artemsemdev/CareBridge/issues/68)). So are observations and alerts (`/api/alerts`, `/api/cases/{caseId}/observations`, `/api/cases/{caseId}/alerts`): the monitoring context serves them under `/api/monitoring` ([#76](https://github.com/artemsemdev/CareBridge/issues/76)). So are tasks and appointments (`/api/tasks`, `/api/appointments`, `/api/cases/{caseId}/tasks`, `/api/cases/{caseId}/appointments`): the coordination context serves them under `/api/coordination`, and the notifications context serves notifications under `/api/notifications` ([#83](https://github.com/artemsemdev/CareBridge/issues/83)). Its mock user is switched off (`Auth__UseMockAuth=false`). Its downstream URLs (`Services:*`) are injected by the AppHost. |
| `legacy-audit` | 5080 | In-memory store, RabbitMQ only. No legacy service publishes to RabbitMQ since #83, so it records nothing new. |
| `legacy-reporting` | 5090 | In-memory read models, RabbitMQ only. Receives no events since #83: the dashboard counts and timelines stay empty. |
| `legacy-ui` | 3000 | React SPA on the Vite dev server, served by the BFF under https://localhost:7100/legacy/ (Vite `base` `/legacy/`). Its API calls are same-origin and go through the BFF with the session cookie and `X-CSRF: 1`; a `401` sends the browser to `/bff/login`. Installs packages first (`legacy-ui-installer`). |
| `legacy-rabbitmq` | assigned | RabbitMQ with the management UI (link in the dashboard). |

The legacy stack has no SQL Server, databases or EF Core migrator any more: the last SQL-backed services (task, appointment and notification) and `tools/db-migrator` were deleted at the coordination cutover ([#83](https://github.com/artemsemdev/CareBridge/issues/83)), and the remaining services keep their state in memory.

Each service gets the configuration keys it already reads (`RabbitMQ:Host`, `RabbitMQ:Port`, `RabbitMQ:User`, `RabbitMQ:Password`) as environment variables, so their `appsettings*.json` files keep `PLACEHOLDER`. Their health checks (`/ready`) decide when they show as healthy.

Open https://localhost:7100/legacy/ for the legacy UI and sign in as a persona. Port 3000 still answers, but its API calls only work through the BFF. The gateway itself is still reachable directly, without authentication, for local debugging:

```bash
curl http://localhost:5000/api/dashboard/summary
curl http://localhost:5000/api/audit
```

Use synthetic data only (ADR-010).

---

## The v2 SPA

The v2 React SPA lives in `src/Frontend` ([#51](https://github.com/artemsemdev/CareBridge/issues/51); not `src/Web`, which would be the same folder as the legacy `src/web` on case-insensitive file systems). It uses pnpm, Vite 8, React 19 with the React Compiler, TypeScript 7 and Tailwind CSS 4; its [README](../../src/Frontend/README.md) has the details, including why ESLint runs on TypeScript 6.

**With Aspire:** `aspire run` starts it as the `web` resource. Aspire runs `pnpm install --frozen-lockfile` (`web-installer`) and then `pnpm dev`. Open it through the BFF at **https://localhost:7100**: the BFF proxies every path that is not `/api`, `/bff`, a health endpoint or `/legacy` to the dev server, the HMR WebSocket included, so hot reload works on the BFF's origin. Start the stack without it with `aspire run -- --AppHost:IncludeWeb=false`.

**On its own:**

```bash
cd src/Frontend
pnpm install          # installs the exact versions in pnpm-lock.yaml
pnpm dev              # http://localhost:5173
pnpm build            # type-check and production build into dist/
```

It calls no API yet; the API client is [#53](https://github.com/artemsemdev/CareBridge/issues/53). The BFF ([#49](https://github.com/artemsemdev/CareBridge/issues/49), [ADR-018](../decisions/018-identity-oidc-bff.md)) serves it from its own origin: the `web` dev server behind it in Aspire, and the `pnpm build` output from the BFF's `wwwroot` when published. The SPA signs in by navigating to `/bff/login?returnUrl=...`, reads the user from `GET /bff/user` and calls `/api/{context}/...`, always with the header `X-CSRF: 1`; see [the BFF README](../../src/Bff/CareBridge.Bff/README.md).

pnpm installs only package versions that are at least 7 days old (`minimumReleaseAge` in `src/Frontend/pnpm-workspace.yaml`). If `pnpm add` fails because the version you asked for is too new, wait until it is 7 days old or pick an older one.

---

## Parameters and secrets

Every credential is an Aspire **parameter**. Nothing is stored in the repository:

| Parameter | Used by | Value |
|---|---|---|
| `postgres-password` | PostgreSQL superuser `postgres` | Generated on first run |
| `messaging-sql-pwd` | SQL container of the Service Bus emulator | Generated on first run |
| `keycloak-password` | Keycloak admin user `admin` | Generated on first run |
| `keycloak-bff-secret` | Client secret of `carebridge-bff` in the realm, passed to the BFF as `Bff__ClientSecret` (#49) | Generated on first run |
| `keycloak-device-simulator-secret` | Client secret of `carebridge-device-simulator` in the realm, passed to the device simulator as `CareBridge__ClientCredentials__ClientSecret` (#73) | Generated on first run |
| `keycloak-cora-password`, `keycloak-dr-lee-password`, `keycloak-omar-password`, `keycloak-ava-password` | Demo persona passwords in the realm | Generated on first run |
| `legacy-rabbitmq-user` | RabbitMQ user | `carebridge` (not a secret, set in `AppHost.cs`) |
| `legacy-rabbitmq-password` | RabbitMQ password | Generated on first run |

Generated values are saved outside the repository in the AppHost's secrets store (`UserSecretsId` `carebridge-apphost`; `aspire secret path` shows the file, under `~/.aspire/secrets/`) and reused on every run, which keeps the data volumes usable. To see a value, reveal the parameter in the dashboard or run `aspire secret get Parameters:postgres-password`.

To choose your own value instead, set it before the first run (or after deleting the matching data volume):

```bash
aspire secret list
aspire secret set Parameters:postgres-password '<your-local-password>'
# or for one run only:
aspire run -- --Parameters:postgres-password='<your-local-password>'
```

The secret scan (`gitleaks`, see [CONTRIBUTING.md](../../CONTRIBUTING.md#secret-hygiene)) still applies: never paste a generated value into a tracked file.

### AppHost switches

The `AppHost` section of `src/AppHost/CareBridge.AppHost/appsettings.json` can be overridden with user secrets, environment variables (`AppHost__LegacyGatewayPort=5100`) or arguments (`aspire run -- --AppHost:IncludeLegacyUi=false`):

| Key | Default | Effect |
|---|---|---|
| `AppHost:IncludeWeb` | `true` | Start the v2 SPA, `web` (needs Node.js and pnpm). |
| `AppHost:IncludeLegacy` | `true` | Start the legacy v0.6 stack: RabbitMQ, the audit and reporting services, the gateway and the legacy SPA. Without it the BFF has no legacy routes: the legacy API paths answer 404 and `/legacy/` shows the v2 SPA's 404 page. The E2E smoke tests (`tests/e2e`, #56) turn it off. |
| `AppHost:IncludeLegacyUi` | `true` | Start the legacy SPA (needs Node.js). Ignored without `AppHost:IncludeLegacy`. |
| `AppHost:PersistData` | `true` | Keep PostgreSQL data in Docker volumes. |
| `AppHost:LegacyGatewayPort` | `5000` | Host port of the legacy gateway (the SPA follows it automatically). |
| `AppHost:BffUrl` | `https://localhost:7100` | Base URL of the v2 BFF. Sets the redirect URIs of the `carebridge-bff` client in the Keycloak realm. |
| `AppHost:UseAzureSqlEdge` | `true` on arm64, else `false` | SQL image of the Service Bus emulator, see below. |
| `AppHost:StartDeviceSimulator` | `false` | Start `device-simulator` with everything else instead of from its Start button (#73). |

---

## Signing in: Keycloak and the demo personas

The `keycloak` resource is the local identity provider of ADR-018. Its realm is code: `infra/keycloak/carebridge-realm.json`, imported by `AddCareBridgeKeycloak` (`src/AppHost/CareBridge.Hosting`) on every start. Keycloak keeps no data volume, so a change to the file takes effect on the next `aspire run`, and changes made in the admin console are lost when it stops.

### Personas and roles

| User name | Display name (`name`) | Role (`roles` claim) | Password parameter |
|---|---|---|---|
| `cora` | Cora | `CareCoordinator` | `keycloak-cora-password` |
| `dr.lee` | Dr. Lee | `Clinician` | `keycloak-dr-lee-password` |
| `omar` | Omar | `OpsManager` | `keycloak-omar-password` |
| `ava` | Ava | `Auditor` | `keycloak-ava-password` |

Names and e-mail addresses (`cora@example.com`, …) are synthetic. The subjects (`sub`) are stable (`synthetic-persona-cora`, …) and match the `Personas` Object Mother in `CareBridge.BuildingBlocks.Testing`, so tokens minted in tests carry the same claims as real ones. Every token carries the persona's single role in a top-level `roles` claim, which is all the services read besides `sub`, `name` and `aud` (ADR-018 §2). The realm holds roles only: the role-to-permission matrix (ADR-018 §4) lives in code (#50).

**Passwords** are generated secret parameters, like every other credential (see [Parameters and secrets](#parameters-and-secrets)). Reveal one in the dashboard (resource `keycloak-cora-password`, …) or read it with `aspire secret get Parameters:keycloak-cora-password`. To choose your own, set it with `aspire secret set Parameters:keycloak-cora-password '<your-local-password>'` before the next start; use letters and digits only, because the value is substituted into the JSON realm file.

**Admin console:** open the `keycloak` endpoint from the dashboard (or `aspire describe`) and sign in as `admin` with the `keycloak-password` parameter. The realm is `carebridge`.

### How the realm is built

- **No secret in the file.** The persona passwords, the BFF and device simulator client secrets and the BFF URL reach the container as environment variables (`CAREBRIDGE_PERSONA_CORA_PASSWORD`, …, `CAREBRIDGE_BFF_CLIENT_SECRET`, `CAREBRIDGE_DEVICE_SIMULATOR_CLIENT_SECRET`, `CAREBRIDGE_BFF_URL`), and the realm file references them with Keycloak's `${VARIABLE}` import placeholders.
- **`carebridge-device-simulator`** (#73) is the one machine client: client credentials grant only, no browser flow, `fullScopeAllowed` off. Its service account (`service-account-carebridge-device-simulator`, `sub` `synthetic-device-simulator`) holds the client role `Observations.Ingest` of `carebridge-monitoring`, which a client role mapper puts in `roles`; `carebridge-monitoring` is a default client scope, so every token it gets has that audience and nothing else. Monitoring trusts it besides the BFF ([Security](security.md#6-client-credentials)).
- **`carebridge-bff`** is a confidential client: authorization code flow only, PKCE with `S256` required, no implicit flow, no direct access grants (ROPC) and no service account. Its redirect URI is `{AppHost:BffUrl}/signin-oidc` and its post-logout redirect URI `{AppHost:BffUrl}/signout-callback-oidc`, the defaults of the ASP.NET Core OpenID Connect handler. Its access token has the audience `carebridge-bff` only, so it is accepted by no context API.
- **Context audiences.** Each context API (`carebridge-care-management`, `-monitoring`, `-coordination`, `-notifications`, `-audit`, `-insights`) is a client that only receives tokens, and a client scope of the same name with an audience mapper. The scopes are *optional* scopes of the BFF, so a login does not request them. The BFF gets one token per audience with standard token exchange (RFC 8693, Keycloak 26.2+), sending both `scope` and `audience`:

  ```text
  POST /realms/carebridge/protocol/openid-connect/token
  grant_type=urn:ietf:params:oauth:grant-type:token-exchange
  subject_token=<the BFF's access token>
  subject_token_type=urn:ietf:params:oauth:token-type:access_token
  scope=carebridge-audit&audience=carebridge-audit
  client_id=carebridge-bff&client_secret=<keycloak-bff-secret>
  ```

  The scope makes the audience available and `audience` limits the new token to it: `aud` is exactly `carebridge-audit`, with the same `sub`, `name` and `roles`. Without the scope Keycloak answers `Requested audience not available`.
- **Claims.** The realm defines its own client scopes (`basic`, `profile`, `email`, `carebridge-roles`), so a token carries `sub`, `name`, `preferred_username`, `email`, `email_verified` and `roles`, and nothing else from the user. The user profile makes the last name optional, so the single-name personas never see an "update your profile" page.

`tests/Identity.Integration.Tests` starts Keycloak with the same helper and realm file and signs every persona in through the real login form; see [Running tests](#running-tests). The BFF (#49) references the authority (`{keycloak}/realms/carebridge`) and the client secret parameter that `AddCareBridgeKeycloak` returns (`bff.WithKeycloak(keycloak)` in run mode; in publish mode the BFF and the contexts use Entra External ID instead, #203).

### Signing in through the BFF

1. Open https://localhost:7100 (or https://localhost:7100/legacy/).
2. The SPA, or a direct visit to https://localhost:7100/bff/login, redirects to the Keycloak login page.
3. Sign in as `cora`, `dr.lee`, `omar` or `ava` with the password from `aspire secret get Parameters:keycloak-cora-password` (or the dashboard).
4. Keycloak redirects back to `/signin-oidc`, and the BFF creates the session and returns you to the page you started from.

`https://localhost:7100/bff/user` (with the header `X-CSRF: 1`) shows who you are: `sub`, `name`, `roles` and the permissions of your role. It never returns a token. Sign out with a `POST /bff/logout` from the SPA; the BFF revokes the refresh token and ends the Keycloak session too.

---

## Apple Silicon (arm64)

Microsoft's SQL Server image (`mcr.microsoft.com/mssql/server`) is amd64-only. Without Docker Desktop's Rosetta emulation it runs under QEMU and crashes on start. On arm64 hosts the AppHost therefore uses **Azure SQL Edge** (`mcr.microsoft.com/azure-sql-edge`, native arm64) for the Service Bus emulator's `messaging-mssql`, and SQL Server 2022 (`mssql/server:2022-latest`) everywhere else. The emulator works on SQL Edge. (The legacy `legacy-sql` used it too until the coordination cutover, #83, deleted it.)

Azure SQL Edge was retired in September 2025 and receives no fixes. That is acceptable for throwaway local stores, and the remaining use disappears when Microsoft ships an arm64 SQL image for the emulator. If you enabled Rosetta in Docker Desktop, you can force SQL Server with `AppHost__UseAzureSqlEdge=false`.

---

## Service defaults (v2 services)

`src/ServiceDefaults/CareBridge.ServiceDefaults` is the shared Aspire service-defaults project for the v2 bounded contexts and the BFF. A v2 service calls:

```csharp
builder.AddServiceDefaults();   // OpenTelemetry, health checks, service discovery, HttpClient resilience
...
app.MapDefaultEndpoints();      // /health/live and /health/ready
```

- **OpenTelemetry:** logs, metrics (ASP.NET Core, HttpClient, runtime, Wolverine, every `CareBridge.*` meter) and traces (ASP.NET Core, HttpClient, Wolverine, every `CareBridge.*` source). The OTLP exporter is enabled when `OTEL_EXPORTER_OTLP_ENDPOINT` is set, which the AppHost does, so telemetry shows up in the dashboard. See [observability.md](observability.md).
- **Health checks:** `/health/live` runs only checks tagged `live`; `/health/ready` runs all checks. Both are mapped in every environment because Azure Container Apps uses them as probes (ADR-017); they return only the aggregate status.
- **Resilience and service discovery:** every `HttpClient` from `IHttpClientFactory` gets the standard resilience handler and resolves Aspire service names.

The **v0.6 services use only the OpenTelemetry part of ServiceDefaults** (`ConfigureOpenTelemetry()`, called from `AddCareBridgeDefaults()`). They keep their `/healthz` + `/ready` + `/startup` health checks and their per-client Polly pipeline (`AddCareBridgeResilience`), because `AddServiceDefaults()` would stack a second resilience handler on every client. Since #42 they log through `ILogger` and the OpenTelemetry exporter (Serilog is gone), and their RabbitMQ publishes and deliveries are spans in the same trace as the request that caused them, so the dashboard shows their logs, metrics and traces like those of a v2 service.

---

## Running tests

Build first; warnings are errors, so a clean build has 0 warnings:

```bash
dotnet build CareBridge.slnx
```

**Unit and architecture tests only** (fast, no Docker):

```bash
dotnet test CareBridge.slnx --filter "FullyQualifiedName!~CareBridge.AppHost.Tests"
```

**All tests:**

```bash
dotnet test CareBridge.slnx
```

This adds `tests/CareBridge.AppHost.Tests`, an Aspire.Hosting.Testing smoke test that starts the whole AppHost (without the two SPAs and without data volumes), waits until every resource is healthy and the two migrators have exited with code 0, then calls the gateway's list endpoints, checks that Keycloak imported the `carebridge` realm and that `GET https://localhost:7100/bff/login` redirects to the realm's authorization endpoint. It needs the ASP.NET Core development certificate (`dotnet dev-certs https`) for the BFF's HTTPS endpoint, so stop a running `aspire run` first: both use port 7100. `AppHostModelTests` and `AppHostBffModelTests` in the same project check how the v2 SPA and the BFF are wired without starting anything. The smoke test **needs a running Docker engine** and takes a few minutes on a cold image cache (it pulls the same images as `aspire run`).

The identity tests need Docker as well, but start only Keycloak (about 30 seconds): `dotnet test tests/Identity.Integration.Tests`. They import the realm file with generated secrets, sign each persona in through the login form with the authorization code flow and PKCE, check the `roles`, `sub` and `name` claims and the token exchange to every context audience, and check that a wrong password, a request without PKCE and the password grant are refused. Without Docker they are skipped; in CI they run in the `integration-tests` job.

The BFF has two test projects. `dotnet test tests/Bff.Tests` needs nothing: it runs the BFF in memory against a fake OIDC provider and an echo API, and covers the session cookie, login, logout, refresh, CSRF, the YARP routes and the headers they forward, security headers, rate limits, SPA hosting and the authorization audit. `dotnet test tests/Bff.Integration.Tests` needs Docker: it signs the four personas in to the BFF through the real Keycloak login form, with the sessions and Data Protection keys in a PostgreSQL container, and checks the token exchange per context audience and the logout at Keycloak.

Format and code style (the same check the pull request has to pass; the pre-commit hook covers whitespace only):

```bash
dotnet format --verify-no-changes CareBridge.slnx   # report
dotnet format CareBridge.slnx                       # fix
```

Frontend checks, the same as the `web` and `legacy-web` CI jobs:

```bash
cd src/Frontend                 # v2 SPA
pnpm install --frozen-lockfile
pnpm lint
pnpm typecheck
pnpm format:check               # pnpm format fixes it
pnpm test:coverage              # Vitest with the coverage gates; pnpm test runs the tests without coverage
pnpm build

cd src/web/carebridge-ui        # legacy SPA
npm install
npm run lint
npm run build
```

---

## Dev container and GitHub Codespaces

`.devcontainer/` defines a Linux (Ubuntu 24.04) development environment with everything this guide installs by hand:

| Component | Source |
|---|---|
| .NET SDK 11.0 | `ghcr.io/devcontainers/features/dotnet` (matches `global.json`) |
| Node.js LTS + npm, pnpm through corepack | `ghcr.io/devcontainers/features/node`, then `corepack enable pnpm` |
| Aspire CLI and VS Code extension | `ghcr.io/microsoft/aspire-devcontainer-feature/aspire` |
| Docker engine (Docker-in-Docker) | `ghcr.io/devcontainers/features/docker-in-docker` |
| gitleaks, lefthook | `.devcontainer/Dockerfile` (pinned versions, SHA-256 verified) |
| VS Code extensions | C# Dev Kit, ESLint, EditorConfig, Aspire |

On creation, `.devcontainer/post-create.sh` enables pnpm, runs `lefthook install`, restores the .NET packages, runs `pnpm install --frozen-lockfile` for the v2 SPA and `npm ci` for the legacy SPA. On every start, `aspire certs trust` creates and trusts the HTTPS development certificate inside the container.

Containers that the AppHost starts run in the dev container's own Docker engine, not in your host's. Their images are cached in a Docker volume (`dind-var-lib-docker-…`) and survive container rebuilds.

### GitHub Codespaces

1. On the repository page, choose **Code → Codespaces → Create codespace on master**. `hostRequirements` asks for at least a **4-core, 16 GB** machine; pick a bigger one if your account offers it.
2. Wait for the post-create step to finish (the terminal shows `Dev container ready`).
3. Run `aspire run`. Open the dashboard from the **Ports** tab (port 17000) or the link in the terminal. The legacy UI is forwarded on port 3000 and the gateway on 5000.
4. Run the tests as in [Running tests](#running-tests); the AppHost smoke test works because Docker runs inside the codespace.

Codespaces run on **linux/amd64**, so the AppHost uses SQL Server 2022 (`mssql/server`) there automatically. In a local dev container on an Apple Silicon Mac, the container is **linux/arm64** and the AppHost uses Azure SQL Edge, exactly as on the host.

### Local dev container

With VS Code and the Dev Containers extension: **Dev Containers: Reopen in Container**. Without VS Code, use the [Dev Containers CLI](https://github.com/devcontainers/cli):

```bash
npx -y @devcontainers/cli up --workspace-folder .
npx -y @devcontainers/cli exec --workspace-folder . aspire run
```

The CLI does not forward ports to the host, so the dashboard and the UI are only reachable from inside the container (`curl http://localhost:5000/api/dashboard/summary`); use VS Code when you want them in your browser.

Everything runs inside one container, so give Docker Desktop at least 8 GB of memory. The first build creates a 2.5 GB image and takes a few minutes; the first `aspire run` inside the container pulls the AppHost's container images (about 5 GB unpacked) again, into the dev container's own engine.

If you open a **git worktree** in a dev container, its `.git` file points to the main repository outside the container: git does not work inside, and post-create skips `lefthook install`. Run git and the hooks on the host in that case.

---

## Git hooks

[lefthook](https://lefthook.dev) runs the hooks in `lefthook.yml` after `lefthook install`:

| Hook | Checks | Notes |
|---|---|---|
| `pre-commit` | gitleaks on the staged changes | Blocks commits that contain secrets. |
| `pre-commit` | `dotnet format whitespace` on staged `*.cs` files | Whitespace and formatting only, about two seconds. Fix with `dotnet format whitespace --folder --include <files>`. |
| `pre-commit` | Prettier and ESLint on staged files in `src/Frontend` (`lint-web`) | Skipped, with a message, until `pnpm install` has created `node_modules`. Fix formatting with `pnpm format`. |
| `pre-commit` | The Vitest tests related to staged TypeScript files in `src/Frontend` (`test-web`, `vitest related --run`) | A few seconds. Skipped, with a message, until `pnpm install` has created `node_modules`. |
| `pre-commit` | ESLint on staged files in `src/web/carebridge-ui` | Skipped, with a message, until `npm install` has created `node_modules`. |
| `commit-msg` | Conventional Commits header (`scripts/check-commit-msg.sh`) | `<type>(<scope>)!: <subject>`; merge, `git revert` and `fixup!` commits pass. |

The hooks only check and never change files. Details and the list of commit types are in [CONTRIBUTING.md](../../CONTRIBUTING.md#git-hooks).

---

## Running one service on its own

Run the AppHost and stop the resource you want to debug (dashboard → resource → Stop), then start it from your IDE or with `dotnet run`. It needs the same environment variables the AppHost injects; the dashboard shows them on the resource's details page. Restart it in the AppHost when you are done.

---

## Troubleshooting

| Problem | Solution |
|---|---|
| `C# AppHost requires .NET SDK version 10.0.100 or later` | The Aspire CLI found an older `dotnet` first on `PATH`. Put the .NET 11 SDK first (for example `export PATH="$HOME/.dotnet:$PATH"`) or set `DOTNET_ROOT`. |
| Container runtime not found / unhealthy | Start Docker Desktop and give it at least 6 GB of memory: PostgreSQL, Keycloak, the Service Bus emulator and its SQL Server (or SQL Edge). |
| `messaging-mssql` keeps restarting on Apple Silicon | Check that `AppHost:UseAzureSqlEdge` is not forced to `false`. The SQL Server image needs Rosetta emulation on arm64. |
| A service is stuck in **Waiting** | A v2 context waits for its database and its migrator (`coordination-migrator`, …), a legacy service for RabbitMQ. Open the migrator's console logs: a non-zero exit code blocks its API. |
| PostgreSQL `password authentication failed` / RabbitMQ `ACCESS_REFUSED` after changing a password | The data volume still holds the old password. Delete the volume (`docker volume ls`, then `docker volume rm carebridge.apphost-<hash>-postgres-data`) or restore the old parameter value. |
| Port 5000 in use | On macOS, the AirPlay Receiver listens on `*:5000`. Aspire binds `localhost:5000` explicitly and wins for local requests, but if the gateway fails to start, turn off AirPlay Receiver (System Settings → General → AirDrop & Handoff) or set `AppHost__LegacyGatewayPort=5100`. |
| Port 3000 in use | Stop the other process, or let the legacy UI run elsewhere: the BFF reaches it by its Aspire endpoint, and the browser uses https://localhost:7100/legacy/. |
| Port 7100 in use | Another `aspire run` (or the AppHost smoke test) is running; stop it. To move the BFF, set `AppHost:BffUrl`, for example `aspire run -- --AppHost:BffUrl=https://localhost:7200`; the realm's redirect URIs follow it. |
| Keycloak says `Invalid parameter: redirect_uri` | The BFF is not on `AppHost:BffUrl`. Open the app at that URL; the realm accepts redirect URIs on it only. |
| `web-installer` fails | Check Node.js and pnpm (`node -v`, then `pnpm -v` in `src/Frontend`), then run `pnpm install --frozen-lockfile` in `src/Frontend` to see the error. `ERR_PNPM_OUTDATED_LOCKFILE` means `package.json` changed without `pnpm install`: run `pnpm install` and commit `pnpm-lock.yaml`. Or start without the SPA: `aspire run -- --AppHost:IncludeWeb=false`. |
| `legacy-ui-installer` fails | Check Node.js/npm (`node -v`), then run `npm install` in `src/web/carebridge-ui` to see the error. Or start without the SPA: `aspire run -- --AppHost:IncludeLegacyUi=false`. |
| Dashboard asks for a token | Use the login URL printed by `aspire run` (it contains `?t=`). |
| Leftover containers after a crash | `aspire stop`, or remove the containers named after the resources (`docker ps`). |
| `Failed to load .../x64/host/fxr/.../libhostfxr.dylib ... incompatible architecture` when the AppHost or a service starts (Apple Silicon) | An x64 .NET install is registered as the default location, so the arm64 apps load the wrong host. Point them at the arm64 SDK, for example `export DOTNET_ROOT="$HOME/.dotnet"` (or `/usr/local/share/dotnet`), in your shell profile. |
| Browser warns about the dashboard certificate, or `aspire run` reports an untrusted certificate | Trust the ASP.NET Core development certificate: `dotnet dev-certs https --trust` (macOS asks for your login keychain password; on Windows confirm the dialog). On Linux and in dev containers, `aspire certs trust` trusts it for OpenSSL-based tools, but browsers keep their own store. If the certificate is broken, recreate it: `dotnet dev-certs https --clean`, then `dotnet dev-certs https --trust`. Or skip HTTPS: `aspire run --launch-profile http`. |
| Containers are slow, restart, or get `OOMKilled` | Docker needs at least 6 GB of memory, 8 GB recommended (Docker Desktop → Settings → Resources; on Windows also the `memory=` limit in `.wslconfig`). Check free disk with `docker system df` and reclaim space with `docker system prune` (it removes stopped containers and dangling images; add `--volumes` only if you want to lose the data volumes). |
| `A compatible .NET SDK was not found` (build, tests or the pre-commit format check) | `global.json` needs SDK 11.0.100 or a later 11.0 feature band. Check `dotnet --list-sdks`; if the SDK lives in `~/.dotnet`, put it first on `PATH` (the hook uses the same `dotnet` as your shell, and GUI git clients use the login `PATH`). |
| The pre-commit `dotnet-format` job fails on every line of a file (Windows) | Git converted line endings to CRLF. Set `git config --global core.autocrlf input`, then re-checkout the file (`git checkout -- <file>`), or work in WSL2. |
| The pre-commit `lint-web` or `test-web` job says "Skipping the web lint" or "Skipping the web tests" | Run `pnpm install` in `src/Frontend` once. |
| The pre-commit `eslint-legacy-ui` job says "Skipping ESLint" | Run `npm install` in `src/web/carebridge-ui` once. |
| The `commit-msg` hook rejects the message | Use `<type>(<optional scope>): <subject>` with a type from [CONTRIBUTING.md](../../CONTRIBUTING.md#3-conventional-commits), for example `fix(bff): forward correlation id on retries`. Your message is kept in `.git/COMMIT_EDITMSG`. |
| Codespace or dev container runs out of memory or disk | Use a machine with at least 4 cores and 16 GB (the `hostRequirements`). Inside the container, `docker system df` and `docker system prune` work on its own Docker engine. |

---

## Docker Compose (deprecated)

`docker-compose.yml` and `.env.example` still describe the old manual setup (Compose for RabbitMQ and Azurite, then one `dotnet run` per service; the SQL Server went with the last SQL-backed services at #83). They are deprecated and will be deleted with the legacy cutover; use `aspire run` instead.

---

## Verification record

The steps in this guide were followed literally, in a fresh clone of the branch, on 2026-12-02:

| Step | macOS 27, Apple Silicon (host) | Linux, Ubuntu 24.04 arm64 (dev container via the Dev Containers CLI) |
|---|---|---|
| Tools | .NET SDK 11.0.100, Aspire CLI 17.0.0, Node.js 26.13, Docker 29.9 (arm64, Rosetta off) | Same versions from the dev container features; Node.js 26.14, pnpm 12.25 (corepack), Docker-in-Docker 29.10 |
| `lefthook install` | Hooks installed | Run by `post-create.sh` |
| `dotnet build CareBridge.slnx` | 0 warnings, 0 errors | 0 warnings, 0 errors |
| Unit and architecture tests | 159 passed, 7 skipped | 159 passed, 7 skipped |
| `dotnet test CareBridge.slnx` (incl. AppHost smoke test) | 160 passed, 7 skipped; smoke test 1 m 12 s | 160 passed, 7 skipped; smoke test 1 m 45 s |
| `aspire run` | 26 resources healthy, migrator exited 0, SQL Edge; gateway `GET`/`POST /api/cases` 200/201 with AirPlay Receiver on, UI 200, dashboard up | Same, inside the container's Docker engine |
| `dotnet format --verify-no-changes CareBridge.slnx` | Passes | Passes |
| Frontend `npm run lint` / `npm run build` | Pass | Pass |
| Git hooks | Bad commit message, unformatted C# file and ESLint errors rejected; good commit accepted; ESLint skipped without `node_modules` | Bad message and unformatted C# file rejected; good commit accepted |

Found while verifying: on a Mac that also has an x64 .NET install, the AppHost needs `DOTNET_ROOT` (see [Troubleshooting](#troubleshooting)). Not verified here: Windows, and an actual GitHub Codespace (linux/amd64, where the AppHost uses SQL Server 2022 instead of SQL Edge).
