using System.Globalization;
using System.Text.Json;
using CareManagement.Domain.Templates;
using CareManagement.Domain.Tests.Support;

namespace CareManagement.Domain.Tests.Templates;

/// <summary>
/// Snapshots (Verify) of a draft plan instantiated from the latest version of each shipped template, for a fixed
/// discharge date: the template version the plan records and every milestone with its due date. A changed template
/// changes its snapshot, so the change is reviewed in the diff; a new template needs its snapshot accepted
/// (Templates/Snapshots/*.verified.json), which is data, not code.
/// </summary>
public sealed class TemplateSnapshotTests
{
    private static readonly JsonSerializerOptions Indented = new() { WriteIndented = true, IndentSize = 2 };

    private static readonly CarePlanTemplateCatalog Catalog = CarePlanTemplateCatalog.LoadEmbedded();

    public static TheoryData<string> TemplateCodes =>
    [
        .. Catalog.LatestTemplates.Select(template => template.Reference.Code),
    ];

    [Theory]
    [MemberData(nameof(TemplateCodes))]
    public Task InstantiatedPlan_MatchesSnapshot(string code)
    {
        var template = Catalog.LatestTemplates.Single(candidate => candidate.Reference.Code == code);
        var plan = template.Instantiate(Synthetic.Discharge).ShouldSucceed()
            .CreateDraft(Guid.CreateVersion7(Synthetic.Now), Synthetic.Now).ShouldSucceed();

        var snapshot = new
        {
            dischargedOn = Date(Synthetic.DischargedOn),
            template = plan.Template.ToString(),
            title = template.Title,
            diagnosisPrefixes = template.DiagnosisPrefixes,
            status = plan.Status.ToString(),
            milestones = plan.Milestones.Select(milestone => new
            {
                code = milestone.Code,
                title = milestone.Title,
                kind = milestone.Kind.ToString(),
                dueOn = Date(milestone.DueDate),
                daysAfterDischarge = milestone.DueDate.DayNumber - Synthetic.DischargedOn.DayNumber,
                status = milestone.Status.ToString(),
            }),
        };

        return Verify(JsonSerializer.Serialize(snapshot, Indented), extension: "json")
            .UseDirectory("Snapshots")
            .UseFileName($"{nameof(TemplateSnapshotTests)}.{code}");
    }

    private static string Date(DateOnly date) => date.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);
}
