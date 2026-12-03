# Acceptance-case catalogs

Legacy behaviors ported **as data, not code** ([test strategy §9](../../docs/testing/test-strategy.md#9-legacy-test-migration)).
Each catalog is a JSON file that lists the cases of one legacy test class: inputs, expected outcome, and the
legacy test the case came from. v2 tests load a catalog and run every case against the new implementation, so a
rule that the legacy code enforced cannot be lost in the rewrite.

| Catalog | Cases | Legacy source | Executed against legacy | Consumed by |
|---|---|---|---|---|
| [`caregap/threshold-evaluator`](caregap/threshold-evaluator.json) | 19 (`TE-01`…`TE-19`), 1 superseded | `CareBridge.CareGapEngine.UnitTests/ThresholdEvaluatorTests.cs` | Yes, all 19 | #70: `Monitoring.Domain.Tests` `ThresholdAcceptanceCasesTests` runs all 19 (TE-17 included) |
| [`audit/audit-event-mapper`](audit/audit-event-mapper.json) | 19 (`AM-01`…`AM-19`) | `CareBridge.AuditService.UnitTests/AuditEventMapperTests.cs` | Yes, all 19 | #84 (`tests/Audit.Domain.Tests`) |
| [`audit/in-memory-audit-store`](audit/in-memory-audit-store.json) | 18 (`AS-01`…`AS-18`) | `CareBridge.AuditService.UnitTests/InMemoryAuditStoreTests.cs` | No, data only | #84 (append-only store) |
| [`audit/audit-event-handler`](audit/audit-event-handler.json) | 7 (`AH-01`…`AH-07`) | `CareBridge.AuditService.UnitTests/AuditEventHandlerTests.cs` | No, data only | #84 (audit consumer) |

63 cases in total: the 19 threshold cases and the 44 audit cases (19 + 18 + 7) named in the test strategy.

## File format

Every catalog follows [`acceptance-catalog.schema.json`](acceptance-catalog.schema.json):

```jsonc
{
  "catalog": "caregap/threshold-evaluator",       // = path under tests/AcceptanceCases, without .json
  "title": "Observation threshold rules",
  "description": "How to read given/when/then in this catalog ...",
  "legacySource": "tests/unit/.../ThresholdEvaluatorTests.cs",
  "consumedBy": ["#70 ..."],
  "cases": [
    {
      "id": "TE-17",                               // stable; never reused or renumbered
      "legacyTest": "Weight_AlwaysReturnsNull_ChangeRuleDeferred",
      "description": "One sentence: the behavior.",
      "status": "superseded",                      // optional; default "active"
      "supersededReason": "Replaced by the weight trend rule in #70 ...",
      "notes": "Optional hints for the v2 implementer.",
      "examples": [ ... ]                          // or "given" / "when" / "then"
    }
  ]
}
```

- **`given` / `when` / `then`** (or **`examples`** for input → outcome tables) hold the case itself. Their shape
  is specific to each catalog and documented in the catalog's `description`, because a threshold rule and an
  audit query have little in common.
- **Values are synthetic** ([ADR-010](../../docs/decisions/010-synthetic-data-only.md)): IDs such as
  `00000000-0000-4000-8000-000000000101`, MRNs such as `SYN-000017`, names with a `Test-` family name, e-mail on
  `example.com`. Where a legacy test used a realistic name (`Jane Doe`, `dr-smith`, `nurse-jane`), the case uses a
  synthetic value and says so in `notes`.
- **`status: superseded`** marks a legacy behavior that v2 deliberately replaces. It still holds for the legacy
  code, so it runs against legacy, and v2 theories skip it (`includeSuperseded: false`, the default).
- **`notes`** record known v2 differences, for example that the actor comes from the token `sub` (ADR-018) or that
  audit payloads are PHI-minimized.

## Using a catalog in a test

`CareBridge.BuildingBlocks.Testing` loads catalogs and turns them into xUnit v3 theory data. Each case becomes its
own test named after its ID and legacy test, for example `Evaluate_MatchesCatalog(testCase: TE-03 BloodPressure_AboveHighThreshold_ReturnsHigh)`.

```csharp
public sealed class ThresholdCase : AcceptanceCase
{
    public IReadOnlyList<ThresholdExample> Examples { get; set; } = [];
}

public static TheoryData<CatalogCase<ThresholdCase>> Cases =>
    AcceptanceCaseCatalog.TheoryData<ThresholdCase>("caregap/threshold-evaluator");

[Theory]
[MemberData(nameof(Cases))]
public void Evaluate_MatchesCatalog(CatalogCase<ThresholdCase> testCase)
{
    var outcomes = testCase.Case.Examples.Select(e => Evaluate(e.ObservationType, e.Value));
    ...
}
```

The loader finds this folder by walking up from the test binaries to `CareBridge.slnx`. Set
`CAREBRIDGE_ACCEPTANCE_CASES` to point it elsewhere.

## Keeping the catalogs honest

[`tests/AcceptanceCases.Tests`](../AcceptanceCases.Tests) checks the catalogs on every `dotnet test`:

- `CatalogIntegrityTests`: every catalog loads, has the expected case count, unique IDs, a superseded reason where
  needed, and a `legacyTest` that still exists in `legacySource`.
- `ThresholdEvaluatorCatalogTests`: runs all 19 threshold cases (superseded included) against the legacy
  `ThresholdEvaluator`.
- `AuditEventMapperCatalogTests`: runs all 19 mapper cases against the legacy `AuditEventMapper`.

The legacy-bound tests are deleted with the legacy code at the cutovers (#76 for CareGapEngine, #89 for
AuditService). The catalogs stay: from then on the v2 domain tests (#70, #84) are what run them.
The threshold catalog already runs in v2: `ThresholdAcceptanceCasesTests` (#70) evaluates every case through the
embedded rule catalog (`Monitoring.Domain.Rules`), with the legacy types mapped to their LOINC codes (blood pressure to
systolic 8480-6, SpO2 to 59408-5, and so on). It includes the superseded TE-17, because a single weight still raises
nothing in v2; the weight trend that replaces legacy's deferral has its own tests (`TrendRuleTests`,
`TrendRuleProperties`).

## Cut-over legacy tests

Legacy tests that had no catalog, and the v2 tests that cover their rules since the cutover that deleted them:

| Cutover | Legacy test | Covered by |
|---|---|---|
| #68 care-management | `CaseDbContextTests.CanAddAndRetrieveCase` | `CareManagement.Api.Tests`: `OpenCaseTests`, `GetCaseTests` |
| #68 care-management | `CaseDbContextTests.CanListCases` | `CareManagement.Api.Tests`: `ListCasesTests` |
| #68 care-management | `CaseDbContextTests.CanUpdateCaseStatus` | `CareManagement.Api.Tests`: `TransitionCaseTests`; `CareManagement.Domain.Tests`: `CaseTests`, `CaseLifecyclePolicyTests` (an invalid transition is now a 409, legacy finding F11) |
| #68 care-management | none: the Care Plan Service had no tests (plan activation, milestone completion from task and appointment events) | `CareManagement.Domain.Tests`: `CarePlanTests`, `MilestoneTests`, `TemplateInstantiationTests`; `CareManagement.Api.Tests`: `GetCarePlanTests`, `CompleteMilestoneTests`, `SkipMilestoneTests`, `MilestoneSchedulerTests`, `CoordinationCompletionTests` |

No catalog targeted the case or care plan services, so none was removed or retargeted at #68.

## Adding a catalog

1. Create `tests/AcceptanceCases/<area>/<name>.json` with `"catalog": "<area>/<name>"` and the `$schema` line.
2. Describe the `given` / `when` / `then` shape in `description`.
3. Add the catalog and its expected case count to `CatalogIntegrityTests` and to the table above.
