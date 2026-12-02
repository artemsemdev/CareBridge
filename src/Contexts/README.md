# src/Contexts

The v2 bounded contexts live here, one folder per context ([ADR-014](../../docs/decisions/014-right-sized-service-decomposition.md)):

```text
src/Contexts/<Context>/
├── <Context>.Domain/      Pure domain model: aggregates, state machines, rules. No infrastructure.
├── <Context>.Api/         Host: vertical-slice features (Features/<Feature>/) and infrastructure.
└── <Context>.Contracts/   Integration events. The only project other contexts may reference.
```

The folder is empty until the first context milestone (M3). Scaffold a context from the repository root with
the `carebridge-context` template:

```bash
dotnet new install ./templates/carebridge-context
dotnet new carebridge-context -n <Context> -o .
```

The folder is named `Contexts`, not `Services`, because the legacy v0.6 code lives in `src/services/` and
macOS file systems are case-insensitive.

See [docs/developer/solution-structure.md](../../docs/developer/solution-structure.md) for the layout, the
dependency rules and the architecture tests that enforce them.
