using System.Globalization;
using CareBridge.BuildingBlocks.Testing.AcceptanceCases;
using CareBridge.CareGapEngine.Services;
using CareBridge.Shared.Contracts.Enums;

namespace AcceptanceCases.Tests.CareGap;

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
/// Runs every threshold case, superseded ones included, against the legacy <see cref="ThresholdEvaluator"/>, so the
/// catalog that #70 ports to the v2 monitoring rules is proven to describe the legacy behavior. Deleted at #76.
/// </summary>
public sealed class ThresholdEvaluatorCatalogTests
{
    public const string Catalog = "caregap/threshold-evaluator";

    public static TheoryData<CatalogCase<ThresholdCase>> Cases =>
        AcceptanceCaseCatalog.TheoryData<ThresholdCase>(Catalog, includeSuperseded: true);

    [Theory]
    [MemberData(nameof(Cases))]
    public void Evaluate_LegacyEvaluator_MatchesCatalog(CatalogCase<ThresholdCase> testCase)
    {
        var examples = testCase.Case.Examples;

        var actual = examples.Select(example => DescribeActual(
            example, ThresholdEvaluator.Evaluate(Enum.Parse<ObservationType>(example.ObservationType), example.Value)));

        actual.ShouldBe(examples.Select(DescribeExpected));
    }

    // Both sides are rendered as the same readable sentence, so a mismatch reads like
    // "BloodPressure 141 -> alert High" vs "BloodPressure 141 -> alert Medium".
    private static string DescribeExpected(ThresholdExample example) =>
        Describe(
            example,
            example.Expected.Alert ? $"alert {example.Expected.Severity}" : "no alert",
            example.Expected.TitleNotBlank ? "title" : null,
            example.Expected.DescriptionContains.Select(text => $"description has '{text}'"));

    private static string DescribeActual(ThresholdExample example, ThresholdEvaluator.AlertInfo? alert) =>
        alert is null
            ? Describe(example, "no alert", null, [])
            : Describe(
                example,
                $"alert {alert.Severity}",
                example.Expected.TitleNotBlank ? (string.IsNullOrWhiteSpace(alert.Title) ? "blank title" : "title") : null,
                example.Expected.DescriptionContains.Select(text =>
                    alert.Description.Contains(text, StringComparison.Ordinal) ? $"description has '{text}'" : $"description lacks '{text}'"));

    private static string Describe(ThresholdExample example, string outcome, string? title, IEnumerable<string> description) =>
        string.Join(
            ", ",
            new[] { string.Create(CultureInfo.InvariantCulture, $"{example.ObservationType} {example.Value} -> {outcome}"), title }
                .Concat(description)
                .OfType<string>());
}
