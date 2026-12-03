using System.Text.Json;
using System.Text.Json.Serialization;

namespace Monitoring.Domain.Rules;

/// <summary>
/// The text of one rule definition file and its name, the input of <see cref="RuleCatalog.Load"/>. The name must be
/// <c>&lt;id&gt;.v&lt;version&gt;.json</c>, for example <c>threshold.heart-rate.v1.json</c>.
/// </summary>
/// <param name="Name">The file name, used to check the id and version and to name the file in load errors.</param>
/// <param name="Json">The definition as JSON.</param>
public sealed record RuleSource(string Name, string Json);

/// <summary>The limits a rule definition file must keep (<c>Rules/Definitions/rule-definition.schema.json</c>).</summary>
public static class RuleDefinitionLimits
{
    /// <summary>The longest rule id.</summary>
    public const int MaxIdLength = 64;

    /// <summary>The longest title of a rule, band or criterion.</summary>
    public const int MaxTitleLength = 200;

    /// <summary>The longest basis of a rule.</summary>
    public const int MaxBasisLength = 500;

    /// <summary>The most bands of a threshold rule, and the most criteria of a trend rule.</summary>
    public const int MaxEntries = 10;

    /// <summary>The longest window of a trend criterion, in hours: 30 days.</summary>
    public const int MaxWindowHours = 720;
}

/// <summary>
/// The JSON shape of a rule definition file (<c>Rules/Definitions/rule-definition.schema.json</c>). Every property is
/// nullable, so <see cref="RuleDefinitionParser"/> reports a missing property by name instead of failing on the first one.
/// </summary>
internal sealed class RuleDocument
{
    /// <summary>Gets or sets the editor hint that points at the JSON Schema; ignored.</summary>
    [JsonPropertyName("$schema")]
    public string? Schema { get; set; }

    public string? Id { get; set; }

    public int? Version { get; set; }

    public string? Title { get; set; }

    public string? ObservationCode { get; set; }

    public string? Basis { get; set; }

    public IReadOnlyList<BandDocument?>? Bands { get; set; }

    public IReadOnlyList<CriterionDocument?>? Criteria { get; set; }
}

/// <summary>The JSON shape of one band of a threshold rule: exactly one of <see cref="Above"/> and <see cref="Below"/>.</summary>
internal sealed class BandDocument
{
    public string? Severity { get; set; }

    public decimal? Above { get; set; }

    public decimal? Below { get; set; }

    public string? Title { get; set; }
}

/// <summary>The JSON shape of one criterion of a trend rule.</summary>
internal sealed class CriterionDocument
{
    public string? Severity { get; set; }

    public int? WindowHours { get; set; }

    public decimal? RiseAbove { get; set; }

    public string? Title { get; set; }
}

/// <summary>
/// Source-generated System.Text.Json metadata for rule files. Strict, like the care plan templates: property names are
/// camelCase and case-sensitive, and an unknown or repeated property is an error, so a typo such as <c>abvoe</c> fails
/// the load instead of silently dropping a band's limit.
/// </summary>
[JsonSourceGenerationOptions(
    PropertyNamingPolicy = JsonKnownNamingPolicy.CamelCase,
    UnmappedMemberHandling = JsonUnmappedMemberHandling.Disallow,
    AllowDuplicateProperties = false,
    ReadCommentHandling = JsonCommentHandling.Disallow,
    AllowTrailingCommas = false)]
[JsonSerializable(typeof(RuleDocument))]
internal sealed partial class RuleJsonContext : JsonSerializerContext;
