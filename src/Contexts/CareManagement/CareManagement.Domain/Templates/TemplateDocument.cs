using System.Text.Json;
using System.Text.Json.Serialization;

namespace CareManagement.Domain.Templates;

/// <summary>
/// The JSON shape of a template file (<c>Templates/care-plan-template.schema.json</c>). Every property is nullable,
/// so <see cref="CarePlanTemplateParser"/> reports a missing property by name instead of failing on the first one.
/// </summary>
internal sealed class TemplateDocument
{
    /// <summary>Gets or sets the editor hint that points at the JSON Schema; ignored.</summary>
    [JsonPropertyName("$schema")]
    public string? Schema { get; set; }

    public string? Code { get; set; }

    public int? Version { get; set; }

    public string? Title { get; set; }

    public IReadOnlyList<string?>? DiagnosisPrefixes { get; set; }

    public IReadOnlyList<TemplateMilestoneDocument?>? Milestones { get; set; }
}

/// <summary>The JSON shape of one milestone in a template file.</summary>
internal sealed class TemplateMilestoneDocument
{
    public string? Code { get; set; }

    public string? Title { get; set; }

    public string? Kind { get; set; }

    public int? DueAfterDays { get; set; }
}

/// <summary>
/// Source-generated System.Text.Json metadata for template files. Strict: property names are camelCase and
/// case-sensitive, and an unknown or repeated property is an error, so a typo such as <c>dueAfterDay</c> fails the
/// load instead of being ignored.
/// </summary>
[JsonSourceGenerationOptions(
    PropertyNamingPolicy = JsonKnownNamingPolicy.CamelCase,
    UnmappedMemberHandling = JsonUnmappedMemberHandling.Disallow,
    AllowDuplicateProperties = false,
    ReadCommentHandling = JsonCommentHandling.Disallow,
    AllowTrailingCommas = false)]
[JsonSerializable(typeof(TemplateDocument))]
internal sealed partial class TemplateJsonContext : JsonSerializerContext;
