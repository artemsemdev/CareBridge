using System.Text.Json.Nodes;
using Monitoring.Domain.Rules;

namespace Monitoring.Domain.Tests.Support;

/// <summary>
/// Synthetic rule definitions as JSON, for loading catalogs from test-supplied sources. The product assembly embeds only
/// the real definitions; broken and edge-case ones live here.
/// </summary>
internal static class RuleJson
{
    /// <summary>A band: <c>above</c> or <c>below</c> a limit.</summary>
    public static JsonObject Band(string severity, decimal? above = null, decimal? below = null)
    {
        var band = new JsonObject { ["severity"] = severity };
        if (above is { } a)
        {
            band["above"] = a;
        }

        if (below is { } b)
        {
            band["below"] = b;
        }

        band["title"] = $"Synthetic {severity} band";
        return band;
    }

    /// <summary>A criterion of a trend rule.</summary>
    public static JsonObject Criterion(string severity, int windowHours, decimal riseAbove) => new()
    {
        ["severity"] = severity,
        ["windowHours"] = windowHours,
        ["riseAbove"] = riseAbove,
        ["title"] = $"Synthetic rise of more than {riseAbove} in {windowHours} hours",
    };

    /// <summary>A valid threshold rule on heart rate, unless other bands or another code are given.</summary>
    public static JsonObject Threshold(string id = "threshold.synthetic", int version = 1, string code = "8867-4", params JsonObject[] bands) =>
        new()
        {
            ["id"] = id,
            ["version"] = version,
            ["title"] = $"Synthetic {id}",
            ["observationCode"] = code,
            ["basis"] = "Synthetic test definition.",
            ["bands"] = new JsonArray([.. (bands.Length > 0 ? bands : [Band("Medium", above: 100), Band("High", above: 130), Band("High", below: 45)])]),
        };

    /// <summary>A valid trend rule on body weight, unless other criteria or another code are given.</summary>
    public static JsonObject Trend(string id = "trend.synthetic", int version = 1, string code = "29463-7", params JsonObject[] criteria) =>
        new()
        {
            ["id"] = id,
            ["version"] = version,
            ["title"] = $"Synthetic {id}",
            ["observationCode"] = code,
            ["basis"] = "Synthetic test definition.",
            ["criteria"] = new JsonArray([.. (criteria.Length > 0 ? criteria : [Criterion("High", 24, 1.5m), Criterion("Medium", 72, 2m)])]),
        };

    /// <summary>Gets a source named after the definition's id and version, as the loader requires.</summary>
    public static RuleSource Source(JsonObject definition) =>
        new($"{definition["id"]}.v{definition["version"]}.json", definition.ToJsonString());

    /// <summary>Loads a catalog from definitions.</summary>
    public static RuleCatalog Load(params JsonObject[] definitions) => RuleCatalog.Load(definitions.Select(Source));
}
