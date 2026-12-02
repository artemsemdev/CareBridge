# Local Development Guide

**Document type:** Developer onboarding
**Last updated:** 2026-12-02

CareBridge runs locally with one command: `aspire run`. The [Aspire](https://aspire.dev) AppHost in `src/AppHost/CareBridge.AppHost` starts the containers, the v0.6 services, the database migrations and the React SPA in the right order, wires their configuration, and opens a dashboard with logs, traces, metrics and health for every resource. No `.env` file, no Docker Compose and no extra terminals are needed.

---

## Prerequisites

| Tool | Version | Purpose |
|---|---|---|
| .NET SDK | 11.0.100+ (pinned in `global.json`) | Builds the AppHost and the services |
| Aspire CLI | 17.x | `aspire run`, `aspire describe`, `aspire logs`, `aspire stop` |
| Docker Desktop (or another OCI runtime) | Latest | Runs PostgreSQL, the Service Bus emulator, Keycloak, Mailpit, SQL Server and RabbitMQ |
| Node.js + npm | 20+ | The legacy React SPA (Vite dev server) |

Install the Aspire CLI:

```bash
# macOS / Linux
curl -sSL https://aspire.dev/install.sh | bash

# Windows (PowerShell)
irm https://aspire.dev/install.ps1 | iex

# Or as a .NET global tool
dotnet tool install --global Aspire.Cli --version 17.0.0
```

Check it with `aspire --version`. If you cannot install the CLI, `dotnet run --project src/AppHost/CareBridge.AppHost` starts the same AppHost.

---

## Run everything

From the repository root (`aspire.config.json` points the CLI at the AppHost):

```bash
aspire run
```

The CLI builds the AppHost and prints the dashboard URL with a one-time login token:

```text
Dashboard:  https://localhost:17000/login?t=<token>
```

Open it to see every resource, its state, health, endpoints, console logs and telemetry. The first start pulls about 4 GB of container images and runs `npm install` for the SPA, so it takes a few minutes; later starts take well under a minute.

Stop with `Ctrl+C` (or `aspire stop` from another terminal). Aspire removes the containers it started; named data volumes are kept.

Without a trusted ASP.NET Core development certificate, use the HTTP launch profile: `aspire run --launch-profile http` (dashboard on http://localhost:15000). Aspire offers to trust the certificate on first run; you can also run `dotnet dev-certs https --trust`.

### Useful CLI commands

```bash
aspire describe                     # every resource with state, health and URLs
aspire wait legacy-gateway          # block until a resource is healthy
aspire logs legacy-case             # console logs of one resource
aspire resource legacy-case restart # restart one resource
aspire stop                         # stop the running AppHost
```

---

## What the AppHost starts

### v2 platform (rewrite plan §3.2)

| Resource | What it is | Notes |
|---|---|---|
| `postgres` | PostgreSQL 18 (`postgres:18`) | Data volume. The v2 bounded contexts add one database each. |
| `messaging` | Azure Service Bus emulator | ADR-016. Topics and subscriptions are declared in the AppHost as contexts are built. Uses its own SQL container, `messaging-mssql`. |
| `keycloak` | Keycloak (local OIDC provider) | ADR-018. Placeholder only: no realm yet (realm as code arrives with the BFF in M2). Admin user `admin`, password in the parameters (below). |
| `mailpit` | Mailpit SMTP server and web inbox | Notification e-mails during development. |

These ports are assigned by Aspire; read them from the dashboard or `aspire describe`.

Each v2 context adds its database, migrator and API with `AddCareBridgeContext`; see [Data access](data-access.md).

### Legacy v0.6 stack (kept running until the legacy cutover, ADR-013)

| Resource | Port | Notes |
|---|---|---|
| `legacy-gateway` | 5000 | BFF/API gateway. Its downstream URLs (`Services:*`) are injected by the AppHost. |
| `legacy-case` | 5010 | |
| `legacy-careplan` | 5020 | |
| `legacy-observation` | 5030 | |
| `legacy-caregap` | 5040 | |
| `legacy-task` | 5050 | |
| `legacy-appointment` | 5060 | |
| `legacy-notification` | 5070 | |
| `legacy-audit` | 5080 | In-memory store, RabbitMQ only |
| `legacy-reporting` | 5090 | In-memory read models, RabbitMQ only |
| `legacy-ui` | 3000 | React SPA on the Vite dev server; `VITE_API_URL` points at the gateway. Installs packages first (`legacy-ui-installer`). |
| `legacy-sql` | assigned | SQL Server with seven databases (`legacy-case-db`, …). Data volume. |
| `legacy-rabbitmq` | assigned | RabbitMQ with the management UI (link in the dashboard). |
| `legacy-db-migrator` | – | Runs `tools/db-migrator` once per start to apply the EF Core migrations, then exits with code 0. The services wait for it. |

Each service gets the configuration keys it already reads (`ConnectionStrings:CaseDb`, …, `RabbitMQ:Host`, `RabbitMQ:Port`, `RabbitMQ:User`, `RabbitMQ:Password`) as environment variables, so their `appsettings*.json` files keep `Password=PLACEHOLDER`. Their health checks (`/ready`) decide when they show as healthy.

Open http://localhost:3000 for the UI, or call the gateway directly:

```bash
curl http://localhost:5000/api/cases
curl -X POST http://localhost:5000/api/cases -H 'Content-Type: application/json' \
  -d '{"patientId":"SYN-0001","patientName":"Synthetic Patient One","diagnosisCode":"I50.9","diagnosisDescription":"Heart failure, unspecified","dischargeDate":"2026-11-30T10:00:00Z"}'
```

Use synthetic data only (ADR-010).

---

## Parameters and secrets

Every credential is an Aspire **parameter**. Nothing is stored in the repository:

| Parameter | Used by | Value |
|---|---|---|
| `postgres-password` | PostgreSQL superuser `postgres` | Generated on first run |
| `messaging-sql-pwd` | SQL container of the Service Bus emulator | Generated on first run |
| `keycloak-password` | Keycloak admin user `admin` | Generated on first run |
| `legacy-sql-password` | SQL Server `sa` (services and migrator) | Generated on first run |
| `legacy-rabbitmq-user` | RabbitMQ user | `carebridge` (not a secret, set in `AppHost.cs`) |
| `legacy-rabbitmq-password` | RabbitMQ password | Generated on first run |

Generated values are saved outside the repository in the AppHost's secrets store (`UserSecretsId` `carebridge-apphost`; `aspire secret path` shows the file, under `~/.aspire/secrets/`) and reused on every run, which keeps the data volumes usable. To see a value, reveal the parameter in the dashboard or run `aspire secret get Parameters:legacy-sql-password`.

To choose your own value instead, set it before the first run (or after deleting the matching data volume):

```bash
aspire secret list
aspire secret set Parameters:legacy-sql-password '<your-local-password>'
# or for one run only:
aspire run -- --Parameters:legacy-sql-password='<your-local-password>'
```

The secret scan (`gitleaks`, see [CONTRIBUTING.md](../../CONTRIBUTING.md#secret-hygiene)) still applies: never paste a generated value into a tracked file.

### AppHost switches

The `AppHost` section of `src/AppHost/CareBridge.AppHost/appsettings.json` can be overridden with user secrets, environment variables (`AppHost__LegacyGatewayPort=5100`) or arguments (`aspire run -- --AppHost:IncludeLegacyUi=false`):

| Key | Default | Effect |
|---|---|---|
| `AppHost:IncludeLegacyUi` | `true` | Start the legacy SPA (needs Node.js). |
| `AppHost:PersistData` | `true` | Keep PostgreSQL and legacy SQL Server data in Docker volumes. |
| `AppHost:LegacyGatewayPort` | `5000` | Host port of the legacy gateway (the SPA follows it automatically). |
| `AppHost:UseAzureSqlEdge` | `true` on arm64, else `false` | SQL image choice, see below. |

---

## Apple Silicon (arm64)

Microsoft's SQL Server image (`mcr.microsoft.com/mssql/server`) is amd64-only. Without Docker Desktop's Rosetta emulation it runs under QEMU and crashes on start. On arm64 hosts the AppHost therefore uses **Azure SQL Edge** (`mcr.microsoft.com/azure-sql-edge`, native arm64) for both `legacy-sql` and the Service Bus emulator's `messaging-mssql`, and SQL Server 2022 (`mssql/server:2022-latest`) everywhere else. The v0.6 EF Core migrations, the services and the emulator all work on SQL Edge.

Azure SQL Edge was retired in September 2025 and receives no fixes. That is acceptable for throwaway local stores, and both uses disappear when the legacy services are cut over and Microsoft ships an arm64 SQL image for the emulator. If you enabled Rosetta in Docker Desktop, you can force SQL Server with `AppHost__UseAzureSqlEdge=false`.

---

## Service defaults (v2 services)

`src/ServiceDefaults/CareBridge.ServiceDefaults` is the shared Aspire service-defaults project for the v2 bounded contexts and the BFF. A v2 service calls:

```csharp
builder.AddServiceDefaults();   // OpenTelemetry, health checks, service discovery, HttpClient resilience
...
app.MapDefaultEndpoints();      // /health/live and /health/ready
```

- **OpenTelemetry:** logs, metrics (ASP.NET Core, HttpClient, runtime, Wolverine) and traces (ASP.NET Core, HttpClient, Wolverine). The OTLP exporter is enabled when `OTEL_EXPORTER_OTLP_ENDPOINT` is set, which the AppHost does, so telemetry shows up in the dashboard.
- **Health checks:** `/health/live` runs only checks tagged `live`; `/health/ready` runs all checks. Both are mapped in every environment because Azure Container Apps uses them as probes (ADR-017); they return only the aggregate status.
- **Resilience and service discovery:** every `HttpClient` from `IHttpClientFactory` gets the standard resilience handler and resolves Aspire service names.

The **v0.6 services do not use ServiceDefaults.** They already have Serilog, their own OpenTelemetry tracing, `/healthz` + `/ready` + `/startup` health checks and a per-client Polly pipeline (`AddCareBridgeResilience`). Adding ServiceDefaults would stack a second resilience handler on every client, and Serilog replaces the logging providers, so the OpenTelemetry log exporter would never run. The dashboard still shows their console logs (structured JSON), health and state. They are replaced context by context, so they are left as they are.

---

## Running tests

```bash
dotnet test CareBridge.slnx
```

This runs the v0.6 unit tests and `tests/CareBridge.AppHost.Tests`, an Aspire.Hosting.Testing smoke test that starts the whole AppHost (without the SPA and without data volumes), waits until every resource is healthy and the migrator has exited with code 0, then calls the gateway's list endpoints. It needs Docker and takes a few minutes on a cold image cache. To skip it:

```bash
dotnet test CareBridge.slnx --filter "FullyQualifiedName!~CareBridge.AppHost.Tests"
```

Frontend checks:

```bash
cd src/web/carebridge-ui
npm install
npm run lint
npm run build
```

---

## Running one service on its own

Run the AppHost and stop the resource you want to debug (dashboard → resource → Stop), then start it from your IDE or with `dotnet run`. It needs the same environment variables the AppHost injects; the dashboard shows them on the resource's details page. Restart it in the AppHost when you are done.

---

## Troubleshooting

| Problem | Solution |
|---|---|
| `C# AppHost requires .NET SDK version 10.0.100 or later` | The Aspire CLI found an older `dotnet` first on `PATH`. Put the .NET 11 SDK first (for example `export PATH="$HOME/.dotnet:$PATH"`) or set `DOTNET_ROOT`. |
| Container runtime not found / unhealthy | Start Docker Desktop and give it at least 6 GB of memory: SQL Server (or SQL Edge) runs twice, plus Keycloak and the emulator. |
| `legacy-sql` or `messaging-mssql` keeps restarting on Apple Silicon | Check that `AppHost:UseAzureSqlEdge` is not forced to `false`. The SQL Server image needs Rosetta emulation on arm64. |
| A service is stuck in **Waiting** | It waits for its database, RabbitMQ and `legacy-db-migrator`. Open the migrator's console logs: a non-zero exit code blocks every SQL-backed service. |
| Login failed for `sa` / RabbitMQ `ACCESS_REFUSED` after changing a password | The data volume still holds the old password. Delete the volume (`docker volume ls`, then `docker volume rm carebridge.apphost-<hash>-legacy-sql-data`) or restore the old parameter value. |
| Port 5000 in use | On macOS, the AirPlay Receiver listens on `*:5000`. Aspire binds `localhost:5000` explicitly and wins for local requests, but if the gateway fails to start, turn off AirPlay Receiver (System Settings → General → AirDrop & Handoff) or set `AppHost__LegacyGatewayPort=5100`. |
| Port 3000 in use | Stop the other process; the gateway's CORS policy only allows `http://localhost:3000`, so the SPA must use that port. |
| `legacy-ui-installer` fails | Check Node.js/npm (`node -v`), then run `npm install` in `src/web/carebridge-ui` to see the error. Or start without the SPA: `aspire run -- --AppHost:IncludeLegacyUi=false`. |
| Dashboard asks for a token | Use the login URL printed by `aspire run` (it contains `?t=`). |
| Leftover containers after a crash | `aspire stop`, or remove the containers named after the resources (`docker ps`). |

---

## Docker Compose (deprecated)

`docker-compose.yml` and `.env.example` still describe the old manual setup (Compose for SQL Server, RabbitMQ and Azurite, then one `dotnet run` per service). They are deprecated and will be deleted with the legacy cutover; use `aspire run` instead.
