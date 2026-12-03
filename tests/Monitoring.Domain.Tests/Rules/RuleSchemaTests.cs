using System.Text.Json.Nodes;
using Monitoring.Domain.Observations;
using Monitoring.Domain.Rules;
using Monitoring.Domain.Tests.Support;

namespace Monitoring.Domain.Tests.Rules;

/// <summary>
/// Keeps Rules/Definitions/rule-definition.schema.json, which editors and reviewers use, in step with the rules the
/// loader enforces, and checks that every definition file points at it.
/// </summary>
public sealed class RuleSchemaTests
{
    private const string SchemaFileName = "rule-definition.schema.json";

    private static readonly JsonNode Schema =
        JsonNode.Parse(File.ReadAllText(Path.Combine(RepositoryPaths.RuleDefinitionsFolder, SchemaFileName)))!;

    private static JsonNode Band => Schema["$defs"]!["band"]!;

    private static JsonNode Criterion => Schema["$defs"]!["criterion"]!;

    [Fact]
    public void Schema_RequiresTheSamePropertiesAsTheLoader()
    {
        Strings(Schema["required"]).ShouldBe(["id", "version", "title", "observationCode", "basis"]);
        Strings(Band["required"]).ShouldBe(["severity", "title"]);
        Strings(Criterion["required"]).ShouldBe(["severity", "windowHours", "riseAbove", "title"]);
        Schema["additionalProperties"]!.GetValue<bool>().ShouldBeFalse();
        Band["additionalProperties"]!.GetValue<bool>().ShouldBeFalse();
        Criterion["additionalProperties"]!.GetValue<bool>().ShouldBeFalse();
    }

    [Fact]
    public void Schema_SeveritiesAndCodesAreTheModels()
    {
        Strings(Schema["$defs"]!["severity"]!["enum"]).ShouldBe(Enum.GetNames<Severity>());
        Strings(Schema["properties"]!["observationCode"]!["enum"]).ShouldBe(ObservationType.All.Select(type => type.Code));
    }

    [Fact]
    public void Schema_LimitsMatchTheLoader()
    {
        Int(Schema["properties"]!["id"]!["maxLength"]).ShouldBe(RuleDefinitionLimits.MaxIdLength);
        Int(Schema["properties"]!["version"]!["minimum"]).ShouldBe(1);
        Int(Schema["properties"]!["title"]!["maxLength"]).ShouldBe(RuleDefinitionLimits.MaxTitleLength);
        Int(Schema["properties"]!["basis"]!["maxLength"]).ShouldBe(RuleDefinitionLimits.MaxBasisLength);
        Int(Schema["properties"]!["bands"]!["maxItems"]).ShouldBe(RuleDefinitionLimits.MaxEntries);
        Int(Schema["properties"]!["criteria"]!["maxItems"]).ShouldBe(RuleDefinitionLimits.MaxEntries);
        Int(Band["properties"]!["title"]!["maxLength"]).ShouldBe(RuleDefinitionLimits.MaxTitleLength);
        Int(Criterion["properties"]!["title"]!["maxLength"]).ShouldBe(RuleDefinitionLimits.MaxTitleLength);
        Int(Criterion["properties"]!["windowHours"]!["maximum"]).ShouldBe(RuleDefinitionLimits.MaxWindowHours);
    }

    [Fact]
    public void EveryDefinitionFile_PointsAtTheSchema()
    {
        var files = RepositoryPaths.RuleDefinitionFiles;

        files.ShouldNotBeEmpty();
        foreach (var path in files)
        {
            JsonNode.Parse(File.ReadAllText(path))!["$schema"]?.GetValue<string>()
                .ShouldBe($"./{SchemaFileName}", Path.GetFileName(path));
        }
    }

    private static string[] Strings(JsonNode? array) => [.. array!.AsArray().Select(item => item!.GetValue<string>())];

    private static int Int(JsonNode? value) => value!.GetValue<int>();
}
