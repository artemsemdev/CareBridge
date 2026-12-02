# ADR-015: Target Technology Stack and Version Support Policy

**Status:** Accepted
**Date:** 2026-12-02
**Deciders:** Solution architect
**Related:** [Rewrite plan §3.2](../v2/rewrite-plan.md#32-technology-stack-versions-verified-2026-12-02), [ADR-013](013-strangler-fig-rewrite.md), ADR-016 (messaging), ADR-018 (identity), [#27](https://github.com/artemsemdev/CareBridge/issues/27)
**Supersedes:** [ADR-005](005-azure-sql-for-transactional-data.md), [ADR-006](006-read-models-cosmos-db.md), [ADR-009](009-react-bff-frontend.md) (identity part decided in ADR-018)

## Context

.NET 9 and .NET 8 reached end of support on **2026-11-10**, the day .NET 11 shipped. All 20 projects in v0.6 target `net9.0`, so the codebase now runs on an unsupported runtime (finding F1).

What v0.6 uses today:

| Area | v0.6 (`v0.6-legacy`) |
|---|---|
| Backend | `net9.0` ×20, EF Core 9.0.3 + SQL Server provider, `RabbitMQ.Client` 7.1.2 (hand-rolled bus), Serilog.AspNetCore 9.0.0, OpenTelemetry 1.11.x (EF Core instrumentation `1.0.0-beta.12`), xUnit 2.9.2 |
| Frontend | React 19.2, React Router 7, TanStack Query 5, Tailwind CSS 3.4, TypeScript 5.9, Vite 8, npm; no tests |
| Infrastructure | `docker-compose.yml` (SQL Server 2022, RabbitMQ 3, Azurite) plus 10 manual `dotnet run` terminals |
| Build hygiene | No `global.json`, no central package management, versions duplicated across 20 `.csproj` files, no Dependabot version updates |

Two ecosystem licensing changes also affect the choice:

- **MediatR** moved to Lucky Penny Software. From 13.0 (July 2025) it is dual-licensed under RPL-1.5 or a commercial license, and needs a license key. 12.5.0 was the last Apache-2.0 release.
- **MassTransit v9** (9.0.0, January 2026) is "a commercial product that must be licensed" (Massient). v8 remains Apache-2.0 and was still being patched in October 2026 (8.5.12).

ADR-005, ADR-006 and ADR-009 fixed parts of the stack (Azure SQL, Cosmos DB, React Router/React 18) that the rewrite plan replaces. A single ADR now records the whole v2 stack and the rules for keeping it supported.

## Decision

### Versions

Versions were checked against official sources on 2026-12-02 (see References). "Line" means we track the latest patch or minor of that line.

| Component | Line | Support status / end | Rationale |
|---|---|---|---|
| **.NET 11 / C# 15** | `net11.0`, SDK 11.0.1xx | STS, GA 2026-11-10, ends **2028-11-14** | Latest runtime. C# 15 union types and closed hierarchies suit aggregate results. STS now lasts 24 months, so it ends the same day as .NET 10 LTS. |
| .NET 10 (fallback) | `net10.0`, C# 14 | LTS, ends **2028-11-14** | Documented fallback only (criteria below). |
| **Aspire** | **17.x** (17.0.0, 2026-11-17) | Only the latest Aspire release is supported. 13.6 went out of support on 2026-11-18. | AppHost, ServiceDefaults, dashboard and `aspire deploy` deployment (ADR-017). Replaces docker-compose. Requires .NET 10 or later. |
| **ASP.NET Core** Minimal APIs | 11.0 | Same as .NET 11 | Endpoint groups, built-in validation (`AddValidation()`, async validators), `Microsoft.AspNetCore.OpenApi` 11 (OpenAPI 3.2 by default) with a Scalar UI. RFC 9457 ProblemDetails. |
| **EF Core + Npgsql** | EF Core 11.0, `Npgsql.EntityFrameworkCore.PostgreSQL` 11.0 | Same as .NET 11; the provider follows EF Core majors | One database per service. Npgsql EF 11.0.0 (2026-11-20) targets `net11.0`. |
| **PostgreSQL** | **18.x** | Community EOL **2030-11-14**; GA on Azure Flexible Server | Replaces SQL Server and Cosmos DB. PG 19 was released 2026-11-19 but is preview-only on Azure (one region), so we evaluate it once it is GA there. |
| **Wolverine** | MIT, line chosen in ADR-016 | 6.x stable (6.67.0); 7.0 in RC (targets `net10.0`/`net11.0`) | Handlers, EF Core outbox/inbox, Azure Service Bus transport. Details in ADR-016. |
| **YARP** | 2.3.x | Supported until the next GA + 6 months (no successor yet) | Reverse proxy inside the BFF. Ships `net8.0` assets, consumed from `net11.0`. |
| **OpenTelemetry .NET** | 1.21.x | No published EOL; we track the latest stable | Logs, metrics and traces → Aspire dashboard / Azure Monitor. Also replaces Serilog. |
| **xUnit v3** | `xunit.v3` 4.x | No published EOL; we track the latest stable | Replaces xUnit 2. Used with Aspire.Hosting.Testing and Testcontainers. |
| **React + React Compiler** | 19.3.x + `babel-plugin-react-compiler` 1.x | No published EOL | 19.3 (2026-09-09) makes View Transitions stable. Compiler 1.0 is stable (Oct 2025) and removes most manual memoization. |
| **TypeScript** | 7.0.x (Go-native `tsc`) | No published EOL | About 10× faster type-checking. 7.0 ships no compiler API, so lint tooling keeps `@typescript/typescript6` side by side (see Consequences). |
| **Vite** | 8.x | Regular patches for the latest minor; security fixes for previous minors and majors | Build and dev server. |
| **Tailwind CSS** | 4.3.x | No published EOL | CSS-first config. Replaces Tailwind 3. |
| **TanStack Router / Query / Table** | Router 1.x, Query 5.x, Table 9.x | No published EOL | Type-safe file routes with search-param validation; server-state cache; headless tables. |
| **shadcn/ui** | `shadcn` CLI 4.x | Components are copied into the repo and owned by us | Accessible Radix-based primitives without a runtime component-library dependency. |
| **React Hook Form + Zod** | RHF 7.x, Zod 4.x | No published EOL | Forms with schema validation shared with the generated API types. |
| **Vitest** | **5.x** | 4.x is maintenance-only | Unit and component tests with RTL and MSW. 5.0 shipped 2026-09-03. |
| **Playwright** | 1.x (1.65) | No published EOL | E2E and accessibility checks (axe). Carries ADR-011 forward. |
| **pnpm** | 12.x | No published EOL | Strict, content-addressed installs. Replaces npm. |

### .NET 10 LTS fallback

We start on .NET 11. We fall back to .NET 10 LTS (`net10.0`, C# 14, EF Core 10 + Npgsql 10, Aspire 17 unchanged) only if, **by the end of M1**, one of the following holds:

1. A required dependency (Wolverine, the Npgsql EF provider, Azure SDKs, the OIDC libraries in ADR-018, or the Container Apps base images) does not work on `net11.0`, and no fix or workaround is available within two weeks.
2. A .NET 11 runtime or SDK defect blocks CI or deployment and has no servicing fix within one monthly Patch Tuesday cycle.
3. An Azure hosting target needed for the demo does not support .NET 11.

Both lines end support on 2028-11-14, so falling back costs C# 15 features, not support time. A fallback is recorded in a superseding ADR.

### Explicitly dropped

- **MediatR**: 13.0 and later need an RPL-1.5 or commercial license. Minimal API endpoints and Wolverine handlers already cover in-process dispatch.
- **MassTransit v9**: commercial license. v8 is free but approaching end of maintenance (see Alternatives). Wolverine (MIT) is used instead.
- **Serilog**: OpenTelemetry logging through `ILogger` and ServiceDefaults covers structured logs and correlates them with traces without a second pipeline.
- **SQL Server**: PostgreSQL 18 is open source, cheaper on Azure, and also covers read models and audit.
- **Cosmos DB**: read models and audit move to PostgreSQL, so one engine covers everything and nothing depends on an emulator.
- **docker-compose as the primary dev path**: replaced by the Aspire AppHost. It runs services and containers with one command, with service discovery and the dashboard.
- **React Router**: TanStack Router was chosen for end-to-end typed routes and search params, and because it fits TanStack Query loaders.

### Version support policy

1. **SDK pinned** in a root `global.json` with `"rollForward": "latestFeature"`, so CI and developers use the same major/minor and pick up patch and feature-band fixes. Node and pnpm are pinned through `packageManager` and `engines` in `package.json`.
2. **Central package management.** `Directory.Packages.props` (`ManagePackageVersionsCentrally`) and a shared `Directory.Build.props` (`TreatWarningsAsErrors`, analyzers, nullable). No version attributes appear in `.csproj` files.
3. **Dependabot weekly** for NuGet, npm/pnpm, GitHub Actions and Docker. Grouped updates: one PR per ecosystem for minor/patch versions, and a separate PR per major version. Security updates are enabled and are not grouped.
4. **Adopt the next .NET release within 6 months of its GA.** .NET 12 is expected in November 2027 (to be confirmed), so the deadline would be May 2028, six months before .NET 11 reaches end of support.
5. **Never run an out-of-support runtime or framework.** This covers .NET, Aspire (only the latest release is supported), PostgreSQL and Node.js. A support end within 90 days opens a P0 issue.
6. **Frontend majors are evaluated each quarter.** We record adopt/defer in an issue, and defer a major only while the current one still gets security fixes.

## Consequences

**Positive:**

- Every component is on a supported line, with known end dates. The earliest is .NET 11 on 2028-11-14, covered by rule 4.
- No commercially licensed runtime dependencies. The whole stack is MIT, Apache-2.0, BSD or PostgreSQL-licensed.
- One database engine and one orchestration path (Aspire) remove SQL Server, Cosmos DB and Compose from local development.
- `global.json`, central package management and Dependabot make upgrades routine PRs instead of rewrites. This fixes F1 and F19 and stops them from recurring.

**Negative:**

- STS plus Aspire's "latest only" policy means more frequent upgrades: an Aspire update every few months and a .NET major every year.
- **TypeScript 7.0 ships no compiler API.** `typescript-eslint` (8.74 supports TS < 6.1) and other API-based tools need `@typescript/typescript6` installed as an npm alias next to TS 7 until TS 7.1 ships an API. Type-checking in CI uses TS 7.
- Aspire 17 and Vitest 5 are newer than the rewrite plan's §3.2 first assumed (Aspire 13.x, Vitest 4). The plan table has been updated.
- YARP 2.3 ships `net8.0` assets and has had no feature release since February 2025. If it falls out of support, the BFF has to switch proxies.
- Wolverine is less widely used than MediatR/MassTransit, which is a learning-curve risk. ADR-016 mitigates it with a spike and a thin publishing seam.

## Alternatives Considered

**.NET 10 LTS only:** This would mean one runtime for three years and broader library support. It was rejected because .NET 11 STS now has the same end date (2028-11-14), so LTS no longer buys extra support time. Staying on .NET 10 would also mean giving up C# 15 and ASP.NET Core 11 improvements in a portfolio project meant to show the current platform. It remains the documented fallback.

**Staying on SQL Server (Azure SQL):** This would keep the most mature EF Core provider and the v0.6 migrations. It was rejected because v2 does not migrate data (ADR-013), ADR-005 itself recorded that Azure SQL costs more than PostgreSQL Flexible Server, the Npgsql provider shipped 11.0 ten days after EF Core 11, and PostgreSQL can also host read models and audit (JSONB), which removes Cosmos DB.

**Blazor instead of React:** This would give a single-language stack and share validation and contracts in C#. It was rejected because the v0.6 UI and test assets are React, the BFF/SPA split (ADR-018) works with either, and React with TanStack and shadcn/ui shows the more common enterprise frontend stack. Blazor would also tie UI upgrades to the .NET cadence.

**MassTransit v8 (free, Apache-2.0):** This is mature and well known, but v8 is in maintenance mode while new development happens in commercial v9. Reports say maintenance ends at the end of 2026 (exact date **to be confirmed** on masstransit.io). Starting a new codebase on an ending line would break policy rule 5. Rejected in favor of Wolverine (ADR-016).

## References

- .NET support policy (release dates, STS/LTS end dates): https://dotnet.microsoft.com/en-us/platform/support/policy/dotnet-core
- What's new in ASP.NET Core in .NET 11 (validation, OpenAPI 3.2): https://learn.microsoft.com/en-us/aspnet/core/release-notes/aspnetcore-11
- EF Core releases: https://learn.microsoft.com/en-us/ef/core/what-is-new/ · https://www.nuget.org/packages/Microsoft.EntityFrameworkCore
- Npgsql EF Core provider: https://www.nuget.org/packages/Npgsql.EntityFrameworkCore.PostgreSQL
- Aspire support policy: https://aspire.dev/support/ · What's new in Aspire 17: https://aspire.dev/whats-new/aspire-17/
- PostgreSQL versioning policy: https://www.postgresql.org/support/versioning/
- Azure Database for PostgreSQL supported versions: https://learn.microsoft.com/en-us/azure/postgresql/configure-maintain/concepts-supported-versions
- YARP support policy: https://github.com/dotnet/yarp/blob/main/docs/roadmap.md
- Wolverine: https://wolverinefx.net · https://github.com/JasperFx/wolverine (MIT)
- MassTransit v9 licensing: https://masstransit.massient.com/introduction/v9-announcement · https://www.nuget.org/packages/MassTransit
- MediatR license: https://github.com/LuckyPennySoftware/MediatR/blob/main/LICENSE.md · https://www.nuget.org/packages/MediatR
- React 19.3: https://react.dev/blog/2026/09/09/react-19-3 · React Compiler v1.0: https://react.dev/blog/2025/10/07/react-compiler-1
- Announcing TypeScript 7.0: https://devblogs.microsoft.com/typescript/announcing-typescript-7-0/
- Vite releases and support: https://vite.dev/releases · Tailwind CSS v4.3: https://tailwindcss.com/blog/tailwindcss-v4-3
- Vitest 5: https://vitest.dev/blog/vitest-5
- `global.json` roll-forward: https://learn.microsoft.com/en-us/dotnet/core/tools/global-json
- Central package management: https://learn.microsoft.com/en-us/nuget/consume-packages/central-package-management
- Dependabot grouped updates: https://docs.github.com/en/code-security/dependabot/dependabot-version-updates/optimizing-pr-creation-version-updates
- npm registry (`npm view`, 2026-12-02) for TanStack, React Hook Form, Zod, shadcn, Playwright, pnpm, typescript-eslint versions
