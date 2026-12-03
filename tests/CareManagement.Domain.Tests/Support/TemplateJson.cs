using System.Text.Json.Nodes;
using CareManagement.Domain.Templates;

namespace CareManagement.Domain.Tests.Support;

/// <summary>
/// Synthetic care plan templates as JSON, for loading catalogs from test-supplied sources. The product assembly
/// embeds only the real templates; broken and edge-case templates live here.
/// </summary>
internal static class TemplateJson
{
    /// <summary>Builds a valid template with milestones due 2, 7, 14, ... days after discharge.</summary>
    public static JsonObject Template(string code, int version = 1, string[]? prefixes = null, int milestones = 2)
    {
        var steps = new JsonArray();
        for (var index = 0; index < milestones; index++)
        {
            steps.Add(new JsonObject
            {
                ["code"] = $"step-{index + 1}",
                ["title"] = $"Synthetic step {index + 1} of {code} v{version}",
                ["kind"] = "PhoneCall",
                ["dueAfterDays"] = index == 0 ? 2 : index * 7,
            });
        }

        return new JsonObject
        {
            ["code"] = code,
            ["version"] = version,
            ["title"] = $"Synthetic {code} template",
            ["diagnosisPrefixes"] = new JsonArray([.. (prefixes ?? []).Select(prefix => JsonValue.Create(prefix))]),
            ["milestones"] = steps,
        };
    }

    /// <summary>Gets a source named after the template's code and version, as the loader requires.</summary>
    public static CarePlanTemplateSource Source(JsonObject template) =>
        new($"{template["code"]}.v{template["version"]}.json", template.ToJsonString());

    /// <summary>Loads a catalog from the templates.</summary>
    public static CarePlanTemplateCatalog Catalog(params JsonObject[] templates) =>
        CarePlanTemplateCatalog.Load(templates.Select(Source));

    /// <summary>Loads the sources and returns the problems the loader reports.</summary>
    public static IReadOnlyList<string> LoadErrors(params CarePlanTemplateSource[] sources) =>
        Should.Throw<CarePlanTemplateException>(() => CarePlanTemplateCatalog.Load(sources)).Errors;
}
