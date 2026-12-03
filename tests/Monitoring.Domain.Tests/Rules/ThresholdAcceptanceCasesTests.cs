using System.Globalization;
using CareBridge.BuildingBlocks.Testing.AcceptanceCases;
using Monitoring.Domain.Observations;
using Monitoring.Domain.Rules;
using Monitoring.Domain.Tests.Support;

namespace Monitoring.Domain.Tests.Rules;

/// <summary>A case of <c>caregap/threshold-evaluator</c>: observation examples and their expected outcomes.</summary>
public sealed class ThresholdCase : AcceptanceCase
{
    public IReadOnlyList<ThresholdExample> Examples { get; set; } = [];
}

public sealed class ThresholdExample
{
    public string ObservationType { get; set; } = string.Empty;

    public decimal Value { get; set; }

    public ThresholdOutcome Expected { get; set; } = new();
}

public sealed class ThresholdOutcome
{
    public bool Alert { get; set; }

    public string? Severity { get; set; }

    public IReadOnlyList<string> DescriptionContains { get; set; } = [];

    public bool TitleNotBlank { get; set; }
}

/// <summary>
/// The legacy threshold catalog (<c>tests/AcceptanceCases/caregap/threshold-evaluator.json</c>, test strategy §9) run
/// against the v2 rules: every one of the 19 cases, TE-17 included. Each example becomes one reading, recorded through
/// the domain in the context's UCUM unit and evaluated by <see cref="RuleCatalog.Evaluate"/> with every shipped rule,
/// trend rules included, on a case without other readings. "alert" means a rule hit.
/// </summary>
/// <remarks>
/// TE-17 is superseded: the legacy evaluator never graded a weight, and v2 replaces that with the weight-gain trend rule.
/// Its examples still hold in v2, because a single weight without earlier readings has no rise and weight has no
/// threshold rule, so it runs here as well; the trend rule's own cases are in <see cref="TrendRuleTests"/>.
/// </remarks>
public sealed class ThresholdAcceptanceCasesTests
{
    public const string Catalog = "caregap/threshold-evaluator";

    /// <summary>The legacy <c>ObservationType</c> names of the catalog and the v2 LOINC types they map to.</summary>
    private static readonly Dictionary<string, ObservationType> LegacyTypes = new(StringComparer.Ordinal)
    {
        ["BloodPressure"] = ObservationType.SystolicBloodPressure,
        ["HeartRate"] = ObservationType.HeartRate,
        ["SpO2"] = ObservationType.OxygenSaturation,
        ["Glucose"] = ObservationType.BloodGlucose,
        ["Temperature"] = ObservationType.BodyTemperature,
        ["Weight"] = ObservationType.BodyWeight,
    };

    private static readonly RuleCatalog Rules = RuleCatalog.LoadEmbedded();

    public static TheoryData<CatalogCase<ThresholdCase>> Cases =>
        AcceptanceCaseCatalog.TheoryData<ThresholdCase>(Catalog, includeSuperseded: true);

    [Fact]
    public void Catalog_HasAll19LegacyCases()
    {
        Cases.Count.ShouldBe(19);
    }

    [Theory]
    [MemberData(nameof(Cases))]
    public void Evaluate_V2Rules_MatchCatalog(CatalogCase<ThresholdCase> testCase)
    {
        var examples = testCase.Case.Examples;

        var actual = examples.Select(example => DescribeActual(example, Evaluate(example)));

        actual.ShouldBe(examples.Select(DescribeExpected));
    }

    private static IReadOnlyList<RuleHit> Evaluate(ThresholdExample example)
    {
        var reading = Readings.Of(LegacyTypes[example.ObservationType], example.Value, Synthetic.Now.AddMinutes(-10), Guid.CreateVersion7());
        return Rules.Evaluate([reading], [reading], Synthetic.Now);
    }

    // Both sides are rendered as the same readable sentence, so a mismatch reads like
    // "BloodPressure 141 -> alert High" vs "BloodPressure 141 -> alert Medium".
    private static string DescribeExpected(ThresholdExample example) =>
        Describe(
            example,
            example.Expected.Alert ? $"alert {example.Expected.Severity}" : "no alert",
            example.Expected.TitleNotBlank ? "title" : null,
            example.Expected.DescriptionContains.Select(text => $"description has '{text}'"));

    private static string DescribeActual(ThresholdExample example, IReadOnlyList<RuleHit> hits) =>
        hits switch
        {
            [] => Describe(example, "no alert", null, []),
            [var hit] => Describe(
                example,
                $"alert {hit.Severity}",
                example.Expected.TitleNotBlank ? (string.IsNullOrWhiteSpace(hit.Title) ? "blank title" : "title") : null,
                example.Expected.DescriptionContains.Select(text =>
                    hit.Description.Contains(text, StringComparison.Ordinal) ? $"description has '{text}'" : $"description lacks '{text}'")),
            _ => Describe(example, $"{hits.Count} alerts ({string.Join(", ", hits)})", null, []),
        };

    private static string Describe(ThresholdExample example, string outcome, string? title, IEnumerable<string> description) =>
        string.Join(
            ", ",
            new[] { string.Create(CultureInfo.InvariantCulture, $"{example.ObservationType} {example.Value} -> {outcome}"), title }
                .Concat(description)
                .OfType<string>());
}
