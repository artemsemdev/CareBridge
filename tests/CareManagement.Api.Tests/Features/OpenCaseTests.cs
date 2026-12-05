using System.Net;
using CareBridge.BuildingBlocks.Testing.Auth;
using CareBridge.BuildingBlocks.Testing.Categories;
using CareManagement.Api.Tests.Infrastructure;
using CareManagement.Domain.CarePlans;
using CareManagement.Domain.Cases;

namespace CareManagement.Api.Tests.Features;

/// <summary><c>POST /api/v1/cases</c>: intake opens the case and activates its care plan in one transaction.</summary>
[Collection(CareManagementApiTestGroup.Name)]
public sealed class OpenCaseTests(CareManagementApiFactory factory)
{
    private static CancellationToken CancellationToken => TestContext.Current.CancellationToken;

    [IntegrationFact]
    public async Task OpenCase_ValidIntake_Returns201WithAnActiveCaseAndItsActivePlan()
    {
        using var client = factory.CreateClient(Personas.Cora);
        var patientRef = CaseApi.NewPatientRef();
        var discharged = CaseApi.Today.AddDays(-2);

        using var response = await CaseApi.PostCaseAsync(client, new { patientRef, primaryDiagnosis = "i509", dischargeDate = discharged });

        response.StatusCode.ShouldBe(HttpStatusCode.Created);
        var opened = await CaseApi.ReadCaseAsync(response);
        response.Headers.Location.ShouldNotBeNull().OriginalString.ShouldBe($"/api/v1/cases/{opened.Id}");
        response.Headers.ETag.ShouldNotBeNull().IsWeak.ShouldBeFalse();

        opened.PatientRef.ShouldBe(patientRef);
        opened.PrimaryDiagnosis.ShouldBe("I50.9", "the code is normalized");
        opened.DischargeDate.ShouldBe(discharged);
        opened.Status.ShouldBe(CaseStatus.Active);
        opened.Outcome.ShouldBeNull();

        var plan = opened.CarePlan.ShouldNotBeNull();
        plan.Status.ShouldBe(CarePlanStatus.Active);
        plan.TemplateCode.ShouldBe("heart-failure", "I50.9 is heart failure");
        plan.TemplateVersion.ShouldBe(1);
        plan.ActivatedAt.ShouldNotBeNull();
        plan.Milestones.ShouldNotBeEmpty();
        plan.Milestones.ShouldAllBe(milestone => milestone.Status == MilestoneStatus.Pending && milestone.DueDate > discharged);
        plan.Milestones.Select(milestone => milestone.DueDate).ShouldBeInOrder(SortDirection.Ascending);
        plan.Milestones.Select(milestone => milestone.Code).ShouldBeUnique();
    }

    [IntegrationTheory]
    [InlineData("I50.9", "heart-failure")]
    [InlineData("I13.0", "heart-failure")]
    [InlineData("J44.1", "copd")]
    [InlineData("Z48.812", "post-surgical")]
    [InlineData("E11.65", "general")]
    public async Task OpenCase_ByPrimaryDiagnosis_SelectsTheCatalogTemplate(string diagnosis, string templateCode)
    {
        using var client = factory.CreateClient(Personas.Cora);

        var (opened, _) = await CaseApi.OpenAsync(client, CaseApi.NewPatientRef(), diagnosis: diagnosis);

        var plan = opened.CarePlan.ShouldNotBeNull();
        plan.TemplateCode.ShouldBe(templateCode);
        plan.TemplateVersion.ShouldBe(1);
    }

    [IntegrationFact]
    public async Task OpenCase_ValidIntake_StoresTheCasePlanAndMilestonesInOneTransaction()
    {
        using var client = factory.CreateClient(Personas.Cora);

        var (opened, _) = await CaseApi.OpenAsync(client, CaseApi.NewPatientRef());

        // PostgreSQL stamps every row with the transaction that wrote it (xmin): one value means one transaction.
        var transactions = await CaseApi.ScalarAsync(factory.Database, """
            select count(distinct writer) from (
                select xmin::text as writer from cases where id = @id
                union all select xmin::text from care_plans where case_id = @id
                union all select m.xmin::text from milestones m join care_plans p on p.id = m.care_plan_id where p.case_id = @id
            ) rows
            """, opened.Id);
        transactions.ShouldBe(1L);
        (await CaseApi.ScalarAsync(factory.Database,
            "select count(*) from milestones m join care_plans p on p.id = m.care_plan_id where p.case_id = @id", opened.Id))
            .ShouldBe((long)opened.CarePlan!.Milestones.Count);
    }

    [IntegrationFact]
    public async Task OpenCase_SameIdempotencyKeyTwice_ReplaysTheFirstResponseAndOpensOneCase()
    {
        using var client = factory.CreateClient(Personas.Cora);
        var patientRef = CaseApi.NewPatientRef();
        var body = new { patientRef, primaryDiagnosis = "J44.1", dischargeDate = CaseApi.Today.AddDays(-1) };
        var key = Guid.NewGuid().ToString();

        using var first = await CaseApi.PostCaseAsync(client, body, key);
        using var replay = await CaseApi.PostCaseAsync(client, body, key);

        first.StatusCode.ShouldBe(HttpStatusCode.Created);
        replay.StatusCode.ShouldBe(HttpStatusCode.Created);
        replay.Headers.GetValues("Idempotent-Replayed").ShouldBe(["true"]);
        replay.Headers.Location.ShouldBe(first.Headers.Location);
        replay.Headers.ETag.ShouldBe(first.Headers.ETag);
        (await replay.Content.ReadAsStringAsync(CancellationToken)).ShouldBe(await first.Content.ReadAsStringAsync(CancellationToken));
        (await CaseApi.ScalarAsync(factory.Database, $"select count(*) from cases where patient_ref = '{patientRef}'"))
            .ShouldBe(1L, "a retry does not open a second case");
    }

    [IntegrationFact]
    public async Task OpenCase_SameIdempotencyKeyWithAnotherBody_Returns422()
    {
        using var client = factory.CreateClient(Personas.Cora);
        var key = Guid.NewGuid().ToString();
        using var first = await CaseApi.PostCaseAsync(client, new { patientRef = CaseApi.NewPatientRef(), primaryDiagnosis = "I50.9", dischargeDate = CaseApi.Today }, key);
        first.StatusCode.ShouldBe(HttpStatusCode.Created);

        using var reused = await CaseApi.PostCaseAsync(client, new { patientRef = CaseApi.NewPatientRef(), primaryDiagnosis = "I50.9", dischargeDate = CaseApi.Today }, key);

        await CaseApi.ShouldBeProblemAsync(reused, HttpStatusCode.UnprocessableEntity);
    }

    public static TheoryData<string, string?, string?, int?, string> InvalidIntakes => new()
    {
        // patientRef, primaryDiagnosis, dischargeDate (days from today), the field that is refused
        { "missing patientRef", null, "I50.9", -1, "patientRef" },
        { "malformed patientRef", "MRN-123456", "I50.9", -1, "patientRef" },
        { "missing primaryDiagnosis", "PT-000123", null, -1, "primaryDiagnosis" },
        { "malformed primaryDiagnosis", "PT-000123", "heart failure", -1, "primaryDiagnosis" },
        { "missing dischargeDate", "PT-000123", "I50.9", null, "dischargeDate" },
        { "dischargeDate in the future", "PT-000123", "I50.9", 1, "dischargeDate" },
        { "dischargeDate over a year ago", "PT-000123", "I50.9", -400, "dischargeDate" },
    };

    [IntegrationTheory]
    [MemberData(nameof(InvalidIntakes))]
    public async Task OpenCase_InvalidField_Returns400NamingTheField(string scenario, string? patientRef, string? diagnosis, int? dischargeDays, string field)
    {
        using var client = factory.CreateClient(Personas.Cora);

        using var response = await CaseApi.PostCaseAsync(client, new
        {
            patientRef,
            primaryDiagnosis = diagnosis,
            dischargeDate = dischargeDays is { } days ? CaseApi.Today.AddDays(days) : (DateOnly?)null,
        });

        (await CaseApi.ShouldBeValidationProblemAsync(response)).ShouldBe([field], scenario);
    }

    [IntegrationFact]
    public async Task OpenCase_EverythingMissing_Returns400NamingEveryField()
    {
        using var client = factory.CreateClient(Personas.Cora);

        using var response = await CaseApi.PostCaseAsync(client, new { });

        (await CaseApi.ShouldBeValidationProblemAsync(response))
            .ShouldBe(["patientRef", "primaryDiagnosis", "dischargeDate"], ignoreOrder: true);
    }

    [IntegrationFact]
    public async Task OpenCase_WithAChosenId_OpensTheCaseWithThatId()
    {
        using var client = factory.CreateClient(Personas.Cora);
        var id = Guid.CreateVersion7();

        using var response = await CaseApi.PostCaseAsync(client, new { id, patientRef = CaseApi.NewPatientRef(), primaryDiagnosis = "I50.9", dischargeDate = CaseApi.Today.AddDays(-3) });

        response.StatusCode.ShouldBe(HttpStatusCode.Created);
        (await CaseApi.ReadCaseAsync(response)).Id.ShouldBe(id);
        response.Headers.Location.ShouldNotBeNull().OriginalString.ShouldBe($"/api/v1/cases/{id}");
    }

    [IntegrationFact]
    public async Task OpenCase_WithATakenId_Returns409AndOpensNothing()
    {
        using var client = factory.CreateClient(Personas.Cora);
        var (opened, _) = await CaseApi.OpenAsync(client, CaseApi.NewPatientRef());
        var patientRef = CaseApi.NewPatientRef();

        using var response = await CaseApi.PostCaseAsync(client, new { id = opened.Id, patientRef, primaryDiagnosis = "J44.1", dischargeDate = CaseApi.Today });

        var problem = await CaseApi.ShouldBeProblemAsync(response, HttpStatusCode.Conflict);
        problem.GetProperty("rule").GetString().ShouldBe("case.id-taken");
        (await CaseApi.ScalarAsync(factory.Database, "select count(*) from cases where id = @id", opened.Id)).ShouldBe(1L);
    }

    [IntegrationFact]
    public async Task OpenCase_WithTheEmptyGuidAsId_Returns400NamingTheId()
    {
        using var client = factory.CreateClient(Personas.Cora);

        using var response = await CaseApi.PostCaseAsync(client, new { id = Guid.Empty, patientRef = CaseApi.NewPatientRef(), primaryDiagnosis = "I50.9", dischargeDate = CaseApi.Today });

        (await CaseApi.ShouldBeValidationProblemAsync(response)).ShouldBe(["id"]);
    }
}
