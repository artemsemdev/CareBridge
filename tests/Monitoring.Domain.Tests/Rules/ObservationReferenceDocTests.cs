using System.Globalization;
using System.Text.Json;
using System.Text.RegularExpressions;
using Monitoring.Domain.Alerts;
using Monitoring.Domain.Observations;
using Monitoring.Domain.Rules;
using Monitoring.Domain.Tests.Support;

namespace Monitoring.Domain.Tests.Rules;

/// <summary>
/// The tables of <c>docs/domain/observation-reference.md</c> (#111) against the code they document: the observation type
/// catalog, the rule definition files the catalog loads, the missed-milestone severity and the alert lifecycle settings
/// of the monitoring API's <c>appsettings.json</c>. A change to a range, a band, a criterion or a setting fails here
/// until the page says the same, like ADR-018's permission matrix in <c>RolePermissionsTests</c>.
/// </summary>
public sealed partial class ObservationReferenceDocTests
{
    private const string None = "—";

    private static readonly RuleCatalog Catalog = RuleCatalog.LoadEmbedded();

    private static readonly string[] Doc = File.ReadAllLines(RepositoryPaths.ObservationReferenceDoc);

    [Fact]
    public void TypeTable_ListsEveryObservationType_InCatalogOrder_WithItsCodeUnitAndRanges()
    {
        var table = ReadTable("Observation type (LOINC display)");

        table.Header.ShouldBe(
            ["Observation type (LOINC display)", "LOINC code", "UCUM unit", "Plausible range", "No-alert range", .. Enum.GetNames<Severity>(), "Rule"],
            "The severity columns are the Severity members, in order.");
        table.Rows.Select(row => row[1]).ShouldBe(ObservationType.All.Select(type => $"`{type.Code}`"), "One row per observation type, in catalog order.");

        foreach (var (row, type) in table.Rows.Zip(ObservationType.All))
        {
            var threshold = Catalog.ThresholdRuleFor(type);
            row[0].ShouldBe(type.Display, type.Code);
            row[2].ShouldBe($"`{type.Unit}`", type.Code);
            ParseRange(row[3]).ShouldBe((type.Minimum, type.Maximum), $"{type.Code}: plausible range");
            row[4].ShouldBe(threshold is null ? None : FormatRange(threshold.NormalLow, threshold.NormalHigh), $"{type.Code}: no-alert range");
        }
    }

    [Fact]
    public void TypeTable_SeverityColumns_AreTheBandsAndCriteriaOfTheLatestRules()
    {
        var table = ReadTable("Observation type (LOINC display)");

        foreach (var (row, type) in table.Rows.Zip(ObservationType.All))
        {
            var threshold = Catalog.ThresholdRuleFor(type);
            var trends = Catalog.TrendRulesFor(type);

            foreach (var severity in Enum.GetValues<Severity>())
            {
                var expected = (threshold?.Bands ?? [])
                    .Where(band => band.Severity == severity)
                    .Select(band => new Limit(band.Direction == ThresholdDirection.Above ? ">" : "<", band.Limit, 0))
                    .Concat(trends
                        .SelectMany(rule => rule.Criteria)
                        .Where(criterion => criterion.Severity == severity)
                        .Select(criterion => new Limit("rise", criterion.RiseAbove, (int)criterion.Window.TotalHours)));

                ParseLimits(row[5 + (int)severity]).ShouldBe(Sorted(expected), $"{type.Code}: {severity}");
            }

            var rules = new[] { threshold?.Reference }.OfType<RuleReference>()
                .Concat(trends.Select(rule => rule.Reference))
                .Select(reference => string.Create(CultureInfo.InvariantCulture, $"`{reference.Id}` v{reference.Version}"));
            row[9].ShouldBe(string.Join(", ", rules), $"{type.Code}: rules");
        }
    }

    [Fact]
    public void AlertsTable_HasTheMissedMilestoneSeverity_AndNoMissedReadingsRule()
    {
        var rows = ReadTable("Alert").Rows.ToDictionary(row => row[0], StringComparer.Ordinal);

        rows["Missed care-plan milestone (`missedMilestone`)"][1].ShouldBe(MissedMilestoneAlertPolicy.Severity.ToString());
        rows["Missed readings"][1].ShouldBe(None);

        // The page says no rule detects missed readings: a new alert type (one would need it) must update the page.
        Enum.GetNames<AlertType>().ShouldBe(
            [nameof(AlertType.Threshold), nameof(AlertType.Trend), nameof(AlertType.MissedMilestone)],
            "A new alert type: document it in docs/domain/observation-reference.md and update this test.");
    }

    [Fact]
    public void SettingsTable_IsTheAlertSectionOfTheMonitoringApiConfiguration()
    {
        const string Prefix = "Monitoring:Alerts:";
        using var settings = JsonDocument.Parse(File.ReadAllText(RepositoryPaths.MonitoringApiAppSettings));
        var configured = settings.RootElement.GetProperty("Monitoring").GetProperty("Alerts").EnumerateObject()
            .ToDictionary(property => Prefix + property.Name, property => property.Value.GetString(), StringComparer.Ordinal);

        var documented = ReadTable("Setting").Rows.ToDictionary(row => row[0].Trim('`'), row => (string?)row[1].Trim('`'), StringComparer.Ordinal);

        documented.ShouldBe(configured, ignoreOrder: true);
    }

    private static Table ReadTable(string firstColumn)
    {
        var start = Array.FindIndex(Doc, line => line.StartsWith($"| {firstColumn} |", StringComparison.Ordinal));
        start.ShouldBeGreaterThanOrEqualTo(0, $"No table whose first column is '{firstColumn}' in {RepositoryPaths.ObservationReferenceDoc}.");

        var header = Cells(Doc[start]);
        var rows = Doc.Skip(start + 2).TakeWhile(line => line.StartsWith('|')).Select(Cells).ToList();
        rows.ShouldNotBeEmpty(firstColumn);
        rows.ShouldAllBe(row => row.Length == header.Length, $"Every row of the '{firstColumn}' table has {header.Length} cells.");
        return new Table(header, rows);
    }

    private static string[] Cells(string line) => [.. line.Trim().Trim('|').Split('|').Select(cell => cell.Trim())];

    private static (decimal Minimum, decimal Maximum) ParseRange(string cell)
    {
        var match = RangeCell().Match(cell);
        match.Success.ShouldBeTrue($"'{cell}' is not a range such as '20 to 300'.");
        return (Number(match.Groups["min"].Value), Number(match.Groups["max"].Value));
    }

    private static string FormatRange(decimal minimum, decimal maximum) =>
        string.Create(CultureInfo.InvariantCulture, $"{minimum:0.##} to {maximum:0.##}");

    private static List<Limit> ParseLimits(string cell)
    {
        if (cell == None)
        {
            return [];
        }

        var limits = new List<Limit>();
        foreach (var term in cell.Split(" or ", StringSplitOptions.TrimEntries))
        {
            if (BandTerm().Match(term) is { Success: true } band)
            {
                limits.Add(new Limit(band.Groups["op"].Value, Number(band.Groups["value"].Value), 0));
            }
            else if (TrendTerm().Match(term) is { Success: true } trend)
            {
                limits.Add(new Limit("rise", Number(trend.Groups["value"].Value), int.Parse(trend.Groups["hours"].Value, CultureInfo.InvariantCulture)));
            }
            else
            {
                throw new ShouldAssertException($"'{term}' is not '> 120', '< 50' or 'rise > 2 in 48 h'.");
            }
        }

        return Sorted(limits);
    }

    private static List<Limit> Sorted(IEnumerable<Limit> limits) =>
        [.. limits.OrderBy(limit => limit.Kind, StringComparer.Ordinal).ThenBy(limit => limit.Value).ThenBy(limit => limit.WindowHours)];

    private static decimal Number(string text) => decimal.Parse(text, NumberStyles.AllowDecimalPoint, CultureInfo.InvariantCulture);

    // 20 to 300, 30 to 38.5
    [GeneratedRegex(@"^(?<min>\d+(\.\d+)?) to (?<max>\d+(\.\d+)?)$")]
    private static partial Regex RangeCell();

    // > 120, < 94
    [GeneratedRegex(@"^(?<op>[<>]) (?<value>\d+(\.\d+)?)$")]
    private static partial Regex BandTerm();

    // rise > 2 in 48 h
    [GeneratedRegex(@"^rise > (?<value>\d+(\.\d+)?) in (?<hours>\d+) h$")]
    private static partial Regex TrendTerm();

    private sealed record Table(string[] Header, List<string[]> Rows);

    /// <summary>A band (<c>&gt;</c> or <c>&lt;</c> a limit; no window) or a trend criterion (a rise within a window).</summary>
    private sealed record Limit(string Kind, decimal Value, int WindowHours);
}
