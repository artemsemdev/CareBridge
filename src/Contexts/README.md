# src/Contexts

The v2 bounded contexts live here, one folder per context ([ADR-014](../../docs/decisions/014-right-sized-service-decomposition.md)):

```text
src/Contexts/<Context>/
├── <Context>.Domain/      Pure domain model: aggregates, state machines, rules. No infrastructure.
├── <Context>.Api/         Host: vertical-slice features (Features/<Feature>/), the DbContext and its migrations,
│                          messaging and telemetry (Infrastructure/).
├── <Context>.Contracts/   Integration events. The only project other contexts may reference.
├── <Context>.Migrator/    Applies the migrations, creates the message store and seeds; runs before the Api.
└── README.md              How to wire the context into the AppHost.
```

| Context | Status |
|---|---|
| [CareManagement](CareManagement/README.md) | M3, built domain-first: `CareManagement.Domain` ([#61](https://github.com/artemsemdev/CareBridge/issues/61), [#62](https://github.com/artemsemdev/CareBridge/issues/62)), then the case intake and query API and the migrator ([#63](https://github.com/artemsemdev/CareBridge/issues/63)), the care plan and milestone API with the milestone scheduler ([#64](https://github.com/artemsemdev/CareBridge/issues/64)), in the AppHost behind the BFF. `CareManagement.Contracts` (#65) follows. |

Scaffold a context from the repository root with the `carebridge-context` template
([templates/carebridge-context](../../templates/carebridge-context/README.md)):

```bash
dotnet new install ./templates/carebridge-context
dotnet new carebridge-context -n <Context> -o .
```

A context can also be built domain-first: start with the generated `<Context>.Domain` project and its
`<Context>.Domain.Tests`, and list the context in `SolutionLayoutTests.ContextsUnderConstruction` until its Api and
Contracts projects exist ([solution structure, section 5](../../docs/developer/solution-structure.md#5-architecture-tests)).

The folder is named `Contexts`, not `Services`, because the legacy v0.6 code lives in `src/services/` and
macOS file systems are case-insensitive.

See [docs/developer/solution-structure.md](../../docs/developer/solution-structure.md) for the layout, the
dependency rules and the architecture tests that enforce them.
