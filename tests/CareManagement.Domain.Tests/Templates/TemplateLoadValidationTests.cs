using System.Text.Json.Nodes;
using CareManagement.Domain.Templates;
using static CareManagement.Domain.Tests.Support.TemplateJson;

namespace CareManagement.Domain.Tests.Templates;

/// <summary>
/// A broken template fails the load, with a message that names the file, the property and the problem. The broken
/// templates are synthetic and supplied by the tests, so the product assembly embeds only real templates.
/// </summary>
public sealed class TemplateLoadValidationTests
{
    private const string BrokenName = "broken.v1.json";

    /// <summary>Breaks a valid template named <c>broken</c>, version 1, in one way each.</summary>
    private static readonly Dictionary<string, Action<JsonObject>> Breakages = new()
    {
        ["code-missing"] = template => template.Remove("code"),
        ["code-not-kebab-case"] = template => template["code"] = "Broken",
        ["code-too-long"] = template => template["code"] = new string('b', 65),
        ["version-missing"] = template => template.Remove("version"),
        ["version-zero"] = template => template["version"] = 0,
        ["title-missing"] = template => template.Remove("title"),
        ["title-blank"] = template => template["title"] = "   ",
        ["title-too-long"] = template => template["title"] = new string('t', 201),
        ["prefixes-missing"] = template => template.Remove("diagnosisPrefixes"),
        ["prefix-lower-case"] = template => template["diagnosisPrefixes"] = new JsonArray("i50"),
        ["prefix-trailing-dot"] = template => template["diagnosisPrefixes"] = new JsonArray("I50."),
        ["prefix-no-letter"] = template => template["diagnosisPrefixes"] = new JsonArray("50"),
        ["prefix-undotted"] = template => template["diagnosisPrefixes"] = new JsonArray("I509"),
        ["prefix-empty"] = template => template["diagnosisPrefixes"] = new JsonArray(""),
        ["prefix-null"] = template => template["diagnosisPrefixes"] = new JsonArray((JsonNode?)null),
        ["prefix-twice"] = template => template["diagnosisPrefixes"] = new JsonArray("I50", "I11.0", "I50"),
        ["milestones-missing"] = template => template.Remove("milestones"),
        ["milestones-empty"] = template => template["milestones"] = new JsonArray(),
        ["milestones-too-many"] = template => template["milestones"] = Template("broken", milestones: 51)["milestones"]!.DeepClone(),
        ["milestone-null"] = template => Milestones(template).Insert(1, null),
        ["milestone-code-missing"] = template => FirstMilestone(template).Remove("code"),
        ["milestone-code-not-kebab-case"] = template => FirstMilestone(template)["code"] = "Step One",
        ["milestone-code-twice"] = template => FirstMilestone(template)["code"] = "step-2",
        ["milestone-title-missing"] = template => FirstMilestone(template).Remove("title"),
        ["milestone-title-blank"] = template => FirstMilestone(template)["title"] = " ",
        ["milestone-title-too-long"] = template => FirstMilestone(template)["title"] = new string('t', 201),
        ["milestone-kind-missing"] = template => FirstMilestone(template).Remove("kind"),
        ["milestone-kind-unknown"] = template => FirstMilestone(template)["kind"] = "HomeVisit",
        ["milestone-kind-number-as-text"] = template => FirstMilestone(template)["kind"] = "1",
        ["milestone-kind-wrong-casing"] = template => FirstMilestone(template)["kind"] = "phonecall",
        ["milestone-due-missing"] = template => FirstMilestone(template).Remove("dueAfterDays"),
        ["milestone-due-negative"] = template => FirstMilestone(template)["dueAfterDays"] = -1,
        ["milestone-due-beyond-a-year"] = template => FirstMilestone(template)["dueAfterDays"] = 366,
    };

    [Theory]
    [InlineData("code-missing", "code: The property is required.")]
    [InlineData("code-not-kebab-case", "code: A template code is lower-case kebab-case")]
    [InlineData("code-too-long", "code: A template code is lower-case kebab-case")]
    [InlineData("version-missing", "version: The property is required.")]
    [InlineData("version-zero", "version: A template version is 1 or higher.")]
    [InlineData("title-missing", "title: The property is required.")]
    [InlineData("title-blank", "title: A template title is 1 to 200 characters.")]
    [InlineData("title-too-long", "title: A template title is 1 to 200 characters.")]
    [InlineData("prefixes-missing", "diagnosisPrefixes: The property is required.")]
    [InlineData("prefix-lower-case", "diagnosisPrefixes[0]: A diagnosis prefix is the start of an ICD-10-CM code")]
    [InlineData("prefix-trailing-dot", "diagnosisPrefixes[0]: A diagnosis prefix is the start of an ICD-10-CM code")]
    [InlineData("prefix-no-letter", "diagnosisPrefixes[0]: A diagnosis prefix is the start of an ICD-10-CM code")]
    [InlineData("prefix-undotted", "diagnosisPrefixes[0]: A diagnosis prefix is the start of an ICD-10-CM code")]
    [InlineData("prefix-empty", "diagnosisPrefixes[0]: A diagnosis prefix is the start of an ICD-10-CM code")]
    [InlineData("prefix-null", "diagnosisPrefixes[0]: A diagnosis prefix is the start of an ICD-10-CM code")]
    [InlineData("prefix-twice", "diagnosisPrefixes[2]: The prefix I50 is listed twice.")]
    [InlineData("milestones-missing", "milestones: The property is required.")]
    [InlineData("milestones-empty", "milestones: A template has 1 to 50 milestones.")]
    [InlineData("milestones-too-many", "milestones: A template has 1 to 50 milestones.")]
    [InlineData("milestone-null", "milestones[1]: A milestone is an object.")]
    [InlineData("milestone-code-missing", "milestones[0].code: The property is required.")]
    [InlineData("milestone-code-not-kebab-case", "milestones[0].code: A milestone code is lower-case kebab-case")]
    [InlineData("milestone-code-twice", "milestones[1].code: The milestone code step-2 is used twice in the template.")]
    [InlineData("milestone-title-missing", "milestones[0].title: The property is required.")]
    [InlineData("milestone-title-blank", "milestones[0].title: A milestone title is 1 to 200 characters.")]
    [InlineData("milestone-title-too-long", "milestones[0].title: A milestone title is 1 to 200 characters.")]
    [InlineData("milestone-kind-missing", "milestones[0].kind: The property is required.")]
    [InlineData("milestone-kind-unknown", "milestones[0].kind: 'HomeVisit' is not a milestone kind; use one of PhoneCall, Appointment,")]
    [InlineData("milestone-kind-number-as-text", "milestones[0].kind: '1' is not a milestone kind")]
    [InlineData("milestone-kind-wrong-casing", "milestones[0].kind: 'phonecall' is not a milestone kind")]
    [InlineData("milestone-due-missing", "milestones[0].dueAfterDays: The property is required.")]
    [InlineData("milestone-due-negative", "milestones[0].dueAfterDays: A milestone falls due 0 to 365 days after discharge.")]
    [InlineData("milestone-due-beyond-a-year", "milestones[0].dueAfterDays: A milestone falls due 0 to 365 days after discharge.")]
    public void Load_BrokenTemplate_FailsAndNamesTheFilePropertyAndProblem(string breakage, string expected)
    {
        var broken = Template("broken");
        Breakages[breakage](broken);

        var errors = LoadErrors(Source(Template("general")), new CarePlanTemplateSource(BrokenName, broken.ToJsonString()));

        errors.ShouldHaveSingleItem().ShouldStartWith($"{BrokenName}: {expected}");
    }

    [Fact]
    public void Breakages_AreAllCoveredByTheTheory()
    {
        var covered = typeof(TemplateLoadValidationTests)
            .GetMethod(nameof(Load_BrokenTemplate_FailsAndNamesTheFilePropertyAndProblem))!
            .GetCustomAttributes(typeof(InlineDataAttribute), inherit: false)
            .Cast<InlineDataAttribute>()
            .Select(data => (string)data.Data[0]!);

        covered.ShouldBe(Breakages.Keys, ignoreOrder: true);
    }

    [Fact]
    public void Load_SeveralProblemsInOneTemplate_ReportsEachOne()
    {
        var broken = Template("broken");
        broken.Remove("title");
        FirstMilestone(broken)["kind"] = "HomeVisit";
        FirstMilestone(broken)["dueAfterDays"] = 400;

        var errors = LoadErrors(Source(Template("general")), new CarePlanTemplateSource(BrokenName, broken.ToJsonString()));

        errors.Count.ShouldBe(3);
        errors.ShouldContain($"{BrokenName}: title: The property is required.");
        errors.ShouldContain(error => error.StartsWith($"{BrokenName}: milestones[0].kind: ", StringComparison.Ordinal));
        errors.ShouldContain(error => error.StartsWith($"{BrokenName}: milestones[0].dueAfterDays: ", StringComparison.Ordinal));
    }

    [Theory]
    [InlineData("{ \"code\": \"broken\", ", "broken.v1.json: ")]
    [InlineData("[]", "broken.v1.json: The JSON value could not be converted")]
    [InlineData("null", "broken.v1.json: The file holds no template object.")]
    public void Load_NotATemplateObject_Fails(string json, string expected)
    {
        var errors = LoadErrors(Source(Template("general")), new CarePlanTemplateSource(BrokenName, json));

        errors.ShouldHaveSingleItem().ShouldStartWith(expected);
    }

    [Fact]
    public void Load_UnknownProperty_FailsSoThatATypoIsNotIgnored()
    {
        var broken = Template("broken");
        var milestone = FirstMilestone(broken);
        milestone["dueAfterDay"] = milestone["dueAfterDays"]!.DeepClone();
        milestone.Remove("dueAfterDays");

        var error = LoadErrors(Source(Template("general")), Source(broken)).ShouldHaveSingleItem();

        error.ShouldStartWith($"{BrokenName}: ");
        error.ShouldContain("dueAfterDay");
    }

    [Fact]
    public void Load_RepeatedProperty_Fails()
    {
        var json = Template("broken").ToJsonString().Replace("\"version\":1", "\"version\":1,\"version\":2", StringComparison.Ordinal);

        var error = LoadErrors(Source(Template("general")), new CarePlanTemplateSource(BrokenName, json)).ShouldHaveSingleItem();

        error.ShouldStartWith($"{BrokenName}: ");
        error.ShouldContain("version");
    }

    [Theory]
    [InlineData("\"version\": \"1\"")]
    [InlineData("\"version\": 1.5")]
    public void Load_VersionNotAnInteger_Fails(string version)
    {
        var json = Template("broken").ToJsonString().Replace("\"version\":1", version, StringComparison.Ordinal);

        LoadErrors(Source(Template("general")), new CarePlanTemplateSource(BrokenName, json))
            .ShouldHaveSingleItem().ShouldContain("$.version");
    }

    [Theory]
    [InlineData("broken.v2.json")]
    [InlineData("broken.json")]
    [InlineData("other.v1.json")]
    [InlineData("broken.v1.JSON")]
    public void Load_FileNameDoesNotMatchCodeAndVersion_Fails(string name)
    {
        var errors = LoadErrors(Source(Template("general")), new CarePlanTemplateSource(name, Template("broken").ToJsonString()));

        errors.ShouldHaveSingleItem().ShouldBe($"{name}: The file name must be broken.v1.json, from the template's code and version.");
    }

    [Fact]
    public void Load_SameVersionTwice_Fails()
    {
        var errors = LoadErrors(Source(Template("general")), Source(Template("copd")), Source(Template("copd", milestones: 3)));

        errors.ShouldHaveSingleItem().ShouldBe("Template copd@1 is defined 2 times; each version is one file.");
    }

    [Fact]
    public void Load_WithoutTheFallbackTemplate_Fails()
    {
        LoadErrors(Source(Template("copd", prefixes: ["J44"])))
            .ShouldHaveSingleItem().ShouldStartWith("The fallback template 'general' is missing");
        LoadErrors().ShouldHaveSingleItem().ShouldStartWith("The fallback template 'general' is missing");
    }

    [Fact]
    public void Load_TwoLatestVersionsClaimTheSamePrefix_FailsAsAmbiguous()
    {
        var errors = LoadErrors(
            Source(Template("general")),
            Source(Template("copd", prefixes: ["J44", "J43"])),
            Source(Template("emphysema", version: 2, prefixes: ["J43"])));

        errors.ShouldHaveSingleItem().ShouldBe(
            "The diagnosis prefix J43 is claimed by more than one template: copd@1, emphysema@2. Each prefix selects one template.");
    }

    [Fact]
    public void Load_AnOlderVersionClaimedThePrefix_IsNotAmbiguous()
    {
        var catalog = Catalog(
            Template("general"),
            Template("copd", version: 1, prefixes: ["J44", "J43"]),
            Template("copd", version: 2, prefixes: ["J44"]),
            Template("emphysema", prefixes: ["J43"]));

        catalog.LatestTemplates.Count.ShouldBe(3);
    }

    [Fact]
    public void Load_ProblemsInSeveralFiles_AreAllInOneException()
    {
        var first = Template("first");
        first.Remove("title");
        var second = Template("second");
        FirstMilestone(second)["dueAfterDays"] = -3;

        var exception = Should.Throw<CarePlanTemplateException>(() =>
            CarePlanTemplateCatalog.Load([Source(first), Source(second)]));

        exception.Errors.Count.ShouldBe(3);
        exception.Message.ShouldStartWith("The care plan templates are invalid (3 problem(s)):");
        exception.Message.ShouldContain("- first.v1.json: title: The property is required.");
        exception.Message.ShouldContain("- second.v1.json: milestones[0].dueAfterDays: ");
        exception.Message.ShouldContain("- The fallback template 'general' is missing");
    }

    [Fact]
    public void Exception_StandardConstructors_KeepTheMessageAsTheOnlyError()
    {
        var inner = new InvalidOperationException("Inner.");

        new CarePlanTemplateException().Errors.ShouldBe(["The care plan templates are invalid."]);
        new CarePlanTemplateException("Broken.").Errors.ShouldBe(["Broken."]);
        var wrapped = new CarePlanTemplateException("Broken.", inner);
        wrapped.Errors.ShouldBe(["Broken."]);
        wrapped.InnerException.ShouldBeSameAs(inner);
    }

    private static JsonArray Milestones(JsonObject template) => template["milestones"]!.AsArray();

    private static JsonObject FirstMilestone(JsonObject template) => Milestones(template)[0]!.AsObject();
}
