using System.Text.Json.Nodes;
using CareManagement.Domain.CarePlans;
using CareManagement.Domain.Templates;
using CareManagement.Domain.Tests.Support;

namespace CareManagement.Domain.Tests.Templates;

/// <summary>
/// Keeps Templates/care-plan-template.schema.json, which editors and reviewers use, in step with the rules the loader
/// enforces, and checks that every template file points at it.
/// </summary>
public sealed class TemplateSchemaTests
{
    private const string SchemaFileName = "care-plan-template.schema.json";

    private static readonly JsonNode Schema =
        JsonNode.Parse(File.ReadAllText(Path.Combine(RepositoryPaths.TemplatesFolder, SchemaFileName)))!;

    private static JsonNode Milestone => Schema["$defs"]!["milestone"]!;

    [Fact]
    public void Schema_RequiresTheSamePropertiesAsTheLoader()
    {
        Strings(Schema["required"]).ShouldBe(["code", "version", "title", "diagnosisPrefixes", "milestones"]);
        Strings(Milestone["required"]).ShouldBe(["code", "title", "kind", "dueAfterDays"]);
        Schema["additionalProperties"]!.GetValue<bool>().ShouldBeFalse();
        Milestone["additionalProperties"]!.GetValue<bool>().ShouldBeFalse();
    }

    [Fact]
    public void Schema_KindsAreTheMilestoneKindNames()
    {
        Strings(Milestone["properties"]!["kind"]!["enum"]).ShouldBe(Enum.GetNames<MilestoneKind>());
    }

    [Fact]
    public void Schema_LimitsMatchTheModel()
    {
        Int(Schema["properties"]!["version"]!["minimum"]).ShouldBe(1);
        Int(Schema["properties"]!["title"]!["maxLength"]).ShouldBe(CarePlanTemplate.MaxTitleLength);
        Int(Schema["properties"]!["milestones"]!["minItems"]).ShouldBe(1);
        Int(Schema["properties"]!["milestones"]!["maxItems"]).ShouldBe(CarePlan.MaxMilestones);
        Int(Milestone["properties"]!["title"]!["maxLength"]).ShouldBe(MilestoneDefinition.MaxTitleLength);
        Int(Milestone["properties"]!["dueAfterDays"]!["minimum"]).ShouldBe(0);
        Int(Milestone["properties"]!["dueAfterDays"]!["maximum"]).ShouldBe(MilestoneDefinition.MaxDaysAfterDischarge);
    }

    [Fact]
    public void EveryTemplateFile_PointsAtTheSchema()
    {
        var templates = Directory.GetFiles(RepositoryPaths.TemplatesFolder, "*.json")
            .Where(path => !path.EndsWith(".schema.json", StringComparison.Ordinal))
            .ToList();

        templates.ShouldNotBeEmpty();
        foreach (var path in templates)
        {
            JsonNode.Parse(File.ReadAllText(path))!["$schema"]?.GetValue<string>()
                .ShouldBe($"./{SchemaFileName}", Path.GetFileName(path));
        }
    }

    private static string[] Strings(JsonNode? array) => [.. array!.AsArray().Select(item => item!.GetValue<string>())];

    private static int Int(JsonNode? value) => value!.GetValue<int>();
}
