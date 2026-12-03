using System.Globalization;
using System.Text.Json;
using System.Text.RegularExpressions;
using Monitoring.Domain.Common;
using Monitoring.Domain.Observations;

namespace Monitoring.Domain.Rules;

/// <summary>One parsed rule definition: a threshold rule or a trend rule.</summary>
/// <param name="Reference">The rule's id and version.</param>
/// <param name="Threshold">The threshold rule, for a <c>threshold.</c> id.</param>
/// <param name="Trend">The trend rule, for a <c>trend.</c> id.</param>
internal sealed record RuleDefinition(RuleReference Reference, ThresholdRule? Threshold, TrendRule? Trend);

/// <summary>
/// Parses one rule definition file and checks it: the id, version and file name, the title and basis, the observation
/// code, and the bands of a threshold rule or the criteria of a trend rule. Reports every problem it finds, each as
/// <c>&lt;file&gt;: &lt;property path&gt;: &lt;problem&gt;</c>.
/// </summary>
/// <remarks>
/// The checks are what make the rules safe to evaluate: a limit inside the type's plausible range (a band outside it
/// could never match), at most two decimal places (the precision of a stored value), within a direction a band further
/// out strictly more severe (so a more extreme value is never less severe), and a normal range between the
/// <c>below</c> and the <c>above</c> limits (so a normal value is never a hit).
/// </remarks>
internal static partial class RuleDefinitionParser
{
    private const string Required = "The property is required.";

    /// <summary>Parses and validates a rule definition file.</summary>
    /// <param name="source">The file.</param>
    /// <param name="errors">Receives every problem found.</param>
    /// <returns>The rule, or <see langword="null"/> when the file has at least one problem.</returns>
    public static RuleDefinition? Parse(RuleSource source, List<string> errors)
    {
        RuleDocument? document;
        try
        {
            document = JsonSerializer.Deserialize(source.Json, RuleJsonContext.Default.RuleDocument);
        }
        catch (JsonException exception)
        {
            errors.Add($"{source.Name}: {exception.Message}");
            return null;
        }

        if (document is null)
        {
            errors.Add($"{source.Name}: The file holds no rule object.");
            return null;
        }

        var problems = new List<string>();
        void Fail(string path, string problem) => problems.Add($"{source.Name}: {path}: {problem}");

        var reference = ParseReference(document, Fail);
        var title = ParseText(document.Title, "title", RuleDefinitionLimits.MaxTitleLength, Fail);
        var basis = ParseText(document.Basis, "basis", RuleDefinitionLimits.MaxBasisLength, Fail);
        var type = ParseType(document.ObservationCode, Fail);

        if (reference is not null)
        {
            var expectedName = string.Create(CultureInfo.InvariantCulture, $"{reference.Id}.v{reference.Version}.json");
            if (!string.Equals(source.Name, expectedName, StringComparison.Ordinal))
            {
                problems.Add($"{source.Name}: The file name must be {expectedName}, from the rule's id and version.");
            }
        }

        ThresholdRule? threshold = null;
        TrendRule? trend = null;
        if (reference?.Kind == RuleKind.Threshold)
        {
            if (document.Criteria is not null)
            {
                Fail("criteria", "A threshold rule has bands, not criteria.");
            }

            var bands = ParseBands(document.Bands, type, Fail);
            if (problems.Count == 0)
            {
                threshold = new ThresholdRule(reference, title!, type!, basis!, bands!);
            }
        }
        else if (reference?.Kind == RuleKind.Trend)
        {
            if (document.Bands is not null)
            {
                Fail("bands", "A trend rule has criteria, not bands.");
            }

            var criteria = ParseCriteria(document.Criteria, type, Fail);
            if (problems.Count == 0)
            {
                trend = new TrendRule(reference, title!, type!, basis!, criteria!);
            }
        }

        errors.AddRange(problems);
        return problems.Count == 0 ? new RuleDefinition(reference!, threshold, trend) : null;
    }

    private static RuleReference? ParseReference(RuleDocument document, Action<string, string> fail)
    {
        var ok = true;
        if (document.Id is null)
        {
            fail("id", Required);
            ok = false;
        }
        else if (document.Id.Length > RuleDefinitionLimits.MaxIdLength || !RuleIdFormat().IsMatch(document.Id))
        {
            fail("id", $"A rule id is 'threshold.' or 'trend.' and a lower-case kebab-case name, at most {RuleDefinitionLimits.MaxIdLength} characters, such as threshold.heart-rate.");
            ok = false;
        }

        if (document.Version is null)
        {
            fail("version", Required);
            ok = false;
        }
        else if (document.Version < 1)
        {
            fail("version", "A rule version is 1 or higher.");
            ok = false;
        }

        return ok ? new RuleReference(document.Id!, document.Version!.Value) : null;
    }

    private static string? ParseText(string? text, string path, int maxLength, Action<string, string> fail)
    {
        var trimmed = text?.Trim();
        if (text is null)
        {
            fail(path, Required);
            return null;
        }

        if (string.IsNullOrEmpty(trimmed) || trimmed.Length > maxLength)
        {
            fail(path, $"The text is 1 to {maxLength} characters.");
            return null;
        }

        return trimmed;
    }

    private static ObservationType? ParseType(string? code, Action<string, string> fail)
    {
        if (code is null)
        {
            fail("observationCode", Required);
            return null;
        }

        var type = ObservationType.FromCode(code);
        if (type.Error is DomainError.ValidationFailed error)
        {
            fail("observationCode", error.Problem);
        }

        return type.Value as ObservationType;
    }

    private static List<ThresholdBand>? ParseBands(IReadOnlyList<BandDocument?>? bands, ObservationType? type, Action<string, string> fail)
    {
        if (bands is null)
        {
            fail("bands", Required);
            return null;
        }

        if (bands.Count is 0 or > RuleDefinitionLimits.MaxEntries)
        {
            fail("bands", $"A threshold rule has 1 to {RuleDefinitionLimits.MaxEntries} bands.");
            return null;
        }

        var valid = new List<ThresholdBand>(bands.Count);
        for (var index = 0; index < bands.Count; index++)
        {
            if (ParseBand(bands[index], $"bands[{index}]", type, fail) is { } band)
            {
                valid.Add(band);
            }
        }

        if (valid.Count != bands.Count)
        {
            return null;
        }

        var ok = CheckOutwardSeverity(valid, ThresholdDirection.Above, fail) & CheckOutwardSeverity(valid, ThresholdDirection.Below, fail);
        var highestBelow = valid.Where(band => band.Direction == ThresholdDirection.Below).Select(band => (decimal?)band.Limit).Max();
        var lowestAbove = valid.Where(band => band.Direction == ThresholdDirection.Above).Select(band => (decimal?)band.Limit).Min();
        if (highestBelow > lowestAbove)
        {
            fail("bands", $"Every 'below' limit must be at most every 'above' limit, so that a normal range exists: below {RuleText.Format(highestBelow!.Value)} overlaps above {RuleText.Format(lowestAbove!.Value)}.");
            ok = false;
        }

        return ok ? valid : null;
    }

    private static ThresholdBand? ParseBand(BandDocument? band, string path, ObservationType? type, Action<string, string> fail)
    {
        if (band is null)
        {
            fail(path, "A band is an object.");
            return null;
        }

        var severity = ParseSeverity(band.Severity, $"{path}.severity", fail);
        var title = ParseText(band.Title, $"{path}.title", RuleDefinitionLimits.MaxTitleLength, fail);
        if ((band.Above is null) == (band.Below is null))
        {
            fail(path, "A band has exactly one limit: 'above' or 'below'.");
            return null;
        }

        var (direction, limit, property) = band.Above is { } above
            ? (ThresholdDirection.Above, above, "above")
            : (ThresholdDirection.Below, band.Below!.Value, "below");
        var limitOk = ParseLimit(limit, $"{path}.{property}", type, fail);

        return severity is not null && title is not null && limitOk
            ? new ThresholdBand(severity.Value, direction, limit, title)
            : null;
    }

    private static bool ParseLimit(decimal limit, string path, ObservationType? type, Action<string, string> fail)
    {
        if (decimal.Round(limit, Measurement.MaxDecimalPlaces) != limit)
        {
            fail(path, $"A limit has at most {Measurement.MaxDecimalPlaces} decimal places, like a stored value.");
            return false;
        }

        if (type is not null && (limit <= type.Minimum || limit >= type.Maximum))
        {
            fail(path, $"The limit must lie strictly inside the plausible range of {type.Display} ({RuleText.Format(type.Minimum)} to {RuleText.Format(type.Maximum)} {type.Unit}), or the band could never match.");
            return false;
        }

        return true;
    }

    /// <summary>Within one direction, from the limit nearest to normal outwards, every band is strictly more severe.</summary>
    private static bool CheckOutwardSeverity(List<ThresholdBand> bands, ThresholdDirection direction, Action<string, string> fail)
    {
        var side = direction == ThresholdDirection.Above ? "above" : "below";
        var outward = bands.Where(band => band.Direction == direction)
            .OrderBy(band => direction == ThresholdDirection.Above ? band.Limit : -band.Limit)
            .ToList();
        for (var index = 1; index < outward.Count; index++)
        {
            var (inner, outer) = (outward[index - 1], outward[index]);
            if (inner.Limit == outer.Limit)
            {
                fail("bands", $"Two bands are {side} {RuleText.Format(outer.Limit)}; each limit has one band.");
                return false;
            }

            if (outer.Severity <= inner.Severity)
            {
                fail(
                    "bands",
                    $"A band further from normal must be more severe: {side} {RuleText.Format(outer.Limit)} ({outer.Severity}) is not more severe than {side} {RuleText.Format(inner.Limit)} ({inner.Severity}).");
                return false;
            }
        }

        return true;
    }

    private static List<TrendCriterion>? ParseCriteria(IReadOnlyList<CriterionDocument?>? criteria, ObservationType? type, Action<string, string> fail)
    {
        if (criteria is null)
        {
            fail("criteria", Required);
            return null;
        }

        if (criteria.Count is 0 or > RuleDefinitionLimits.MaxEntries)
        {
            fail("criteria", $"A trend rule has 1 to {RuleDefinitionLimits.MaxEntries} criteria.");
            return null;
        }

        var valid = new List<TrendCriterion>(criteria.Count);
        var ok = true;
        for (var index = 0; index < criteria.Count; index++)
        {
            var path = $"criteria[{index}]";
            if (ParseCriterion(criteria[index], path, type, fail) is not { } criterion)
            {
                ok = false;
            }
            else if (valid.Exists(other => other.Window == criterion.Window))
            {
                fail($"{path}.windowHours", $"Two criteria have a window of {criterion.Window.TotalHours:0} hours; each window has one criterion.");
                ok = false;
            }
            else
            {
                valid.Add(criterion);
            }
        }

        return ok ? valid : null;
    }

    private static TrendCriterion? ParseCriterion(CriterionDocument? criterion, string path, ObservationType? type, Action<string, string> fail)
    {
        if (criterion is null)
        {
            fail(path, "A criterion is an object.");
            return null;
        }

        var severity = ParseSeverity(criterion.Severity, $"{path}.severity", fail);
        var title = ParseText(criterion.Title, $"{path}.title", RuleDefinitionLimits.MaxTitleLength, fail);
        var ok = severity is not null && title is not null;

        if (criterion.WindowHours is null)
        {
            fail($"{path}.windowHours", Required);
            ok = false;
        }
        else if (criterion.WindowHours is < 1 or > RuleDefinitionLimits.MaxWindowHours)
        {
            fail($"{path}.windowHours", $"A window is 1 to {RuleDefinitionLimits.MaxWindowHours} hours.");
            ok = false;
        }

        if (criterion.RiseAbove is not { } rise)
        {
            fail($"{path}.riseAbove", Required);
            ok = false;
        }
        else if (decimal.Round(rise, Measurement.MaxDecimalPlaces) != rise)
        {
            fail($"{path}.riseAbove", $"A rise has at most {Measurement.MaxDecimalPlaces} decimal places, like a stored value.");
            ok = false;
        }
        else if (rise <= 0 || (type is not null && rise >= type.Maximum - type.Minimum))
        {
            fail($"{path}.riseAbove", "A rise is more than 0 and less than the width of the type's plausible range, or the criterion could never be met.");
            ok = false;
        }

        return ok
            ? new TrendCriterion(severity!.Value, TimeSpan.FromHours(criterion.WindowHours!.Value), criterion.RiseAbove!.Value, title!)
            : null;
    }

    private static Severity? ParseSeverity(string? name, string path, Action<string, string> fail)
    {
        if (name is null)
        {
            fail(path, Required);
            return null;
        }

        // The exact name only: no numbers, no other casing.
        if (!Enum.GetNames<Severity>().Contains(name, StringComparer.Ordinal))
        {
            fail(path, $"'{name}' is not a severity; use one of {string.Join(", ", Enum.GetNames<Severity>())}.");
            return null;
        }

        return Enum.Parse<Severity>(name);
    }

    [GeneratedRegex(@"^(threshold|trend)\.[a-z0-9]+(-[a-z0-9]+)*$", RegexOptions.CultureInvariant)]
    private static partial Regex RuleIdFormat();
}
