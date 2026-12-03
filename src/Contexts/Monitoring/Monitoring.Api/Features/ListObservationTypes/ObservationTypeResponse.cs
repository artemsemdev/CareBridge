using System.ComponentModel;
using Monitoring.Domain.Observations;
using Monitoring.Domain.Rules;

namespace Monitoring.Api.Features.ListObservationTypes;

/// <summary>The response of <c>GET /api/v1/observation-types</c>.</summary>
/// <param name="Items">Every observation type the context records, in the catalog's order.</param>
internal sealed record ObservationTypeListResponse(
    [property: Description("Every observation type the context records, in the catalog's order.")]
    IReadOnlyList<ObservationTypeResponse> Items)
{
    /// <summary>Maps the observation catalog and the rules that evaluate each type.</summary>
    /// <param name="rules">The rule catalog.</param>
    /// <returns>The response.</returns>
    public static ObservationTypeListResponse From(RuleCatalog rules)
    {
        ArgumentNullException.ThrowIfNull(rules);
        return new([.. ObservationType.All.Select(type => ObservationTypeResponse.From(type, rules))]);
    }
}

/// <summary>An observation type, its plausible range and the rules that evaluate it.</summary>
/// <param name="Code">The LOINC code.</param>
/// <param name="Display">The LOINC display name.</param>
/// <param name="Unit">The UCUM unit the context records the type in.</param>
/// <param name="PlausibleRange">The values ingestion accepts.</param>
/// <param name="ThresholdRule">The threshold rule, or null when the type has none.</param>
/// <param name="TrendRules">The trend rules that follow the type.</param>
internal sealed record ObservationTypeResponse(
    [property: Description("The LOINC code, for example 8867-4. The code a reading is recorded with.")]
    string Code,
    [property: Description("The LOINC display name.")]
    string Display,
    [property: Description("The UCUM unit the context records the type in, for example /min. A reading in another unit is refused.")]
    string Unit,
    [property: Description("The values ingestion accepts, both bounds included. A value outside is refused as a device artefact or a typing error.")]
    RangeResponse PlausibleRange,
    [property: Description("The severity bands that grade each reading of the type, or null when no threshold rule evaluates it (body weight).")]
    ThresholdRuleResponse? ThresholdRule,
    [property: Description("The trend rules that follow a case's readings of the type over time, such as the weight gain. Empty for most types.")]
    IReadOnlyList<TrendRuleResponse> TrendRules)
{
    /// <summary>Maps an observation type.</summary>
    public static ObservationTypeResponse From(ObservationType type, RuleCatalog rules) =>
        new(
            type.Code,
            type.Display,
            type.Unit,
            new RangeResponse(type.Minimum, type.Maximum),
            rules.ThresholdRuleFor(type) is { } threshold ? ThresholdRuleResponse.From(threshold) : null,
            [.. rules.TrendRulesFor(type).Select(TrendRuleResponse.From)]);
}

/// <summary>A range of values, both bounds included.</summary>
/// <param name="Minimum">The lowest value.</param>
/// <param name="Maximum">The highest value.</param>
internal sealed record RangeResponse(
    [property: Description("The lowest value, included.")] decimal Minimum,
    [property: Description("The highest value, included.")] decimal Maximum);

/// <summary>A threshold rule: its id and version, the normal range and the severity bands.</summary>
internal sealed record ThresholdRuleResponse(
    [property: Description("The stable rule id, for example threshold.heart-rate. Alerts name the rule that raised them.")]
    string Id,
    [property: Description("The version of the rule's definition that is evaluated now.")]
    int Version,
    [property: Description("What the rule checks.")]
    string Title,
    [property: Description("The values that raise no hit, both bounds included: between the highest 'below' limit and the lowest 'above' limit.")]
    RangeResponse NormalRange,
    [property: Description("The bands, most severe first. A value strictly beyond a band's limit is at least the band's severity; the most severe band that contains a value wins.")]
    IReadOnlyList<ThresholdBandResponse> Bands)
{
    /// <summary>Maps a threshold rule.</summary>
    public static ThresholdRuleResponse From(ThresholdRule rule) =>
        new(
            rule.Reference.Id,
            rule.Reference.Version,
            rule.Title,
            new RangeResponse(rule.NormalLow, rule.NormalHigh),
            [.. rule.Bands.Select(band => new ThresholdBandResponse(band.Severity, band.Direction, band.Limit, band.Title))]);
}

/// <summary>One severity band of a threshold rule.</summary>
internal sealed record ThresholdBandResponse(
    [property: Description("The severity of a value in the band: low, medium, high or critical.")]
    Severity Severity,
    [property: Description("above: values strictly greater than the limit; below: values strictly less than the limit.")]
    ThresholdDirection Direction,
    [property: Description("The limit, in the type's unit. The limit itself is not in the band.")]
    decimal Limit,
    [property: Description("The title of a hit in the band.")]
    string Title);

/// <summary>A trend rule: its id and version and its criteria.</summary>
internal sealed record TrendRuleResponse(
    [property: Description("The stable rule id, for example trend.weight-gain.")]
    string Id,
    [property: Description("The version of the rule's definition that is evaluated now.")]
    int Version,
    [property: Description("What the rule checks.")]
    string Title,
    [property: Description("The criteria, most severe first. The rise is a reading minus the lowest reading of the case in the window that ends at it.")]
    IReadOnlyList<TrendCriterionResponse> Criteria)
{
    /// <summary>Maps a trend rule.</summary>
    public static TrendRuleResponse From(TrendRule rule) =>
        new(
            rule.Reference.Id,
            rule.Reference.Version,
            rule.Title,
            [.. rule.Criteria.Select(criterion => new TrendCriterionResponse(criterion.Severity, (int)criterion.Window.TotalHours, criterion.RiseAbove, criterion.Title))]);
}

/// <summary>One criterion of a trend rule.</summary>
internal sealed record TrendCriterionResponse(
    [property: Description("The severity of a rise that meets the criterion.")]
    Severity Severity,
    [property: Description("The length of the window in hours, both ends included.")]
    int WindowHours,
    [property: Description("A rise strictly greater than this, in the type's unit, meets the criterion.")]
    decimal RiseAbove,
    [property: Description("The title of a hit on the criterion.")]
    string Title);
