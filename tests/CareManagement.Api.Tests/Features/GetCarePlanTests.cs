using System.Globalization;
using System.Net;
using CareBridge.BuildingBlocks.Testing.Auth;
using CareBridge.BuildingBlocks.Testing.Categories;
using CareManagement.Api.Infrastructure.Persistence;
using CareManagement.Api.Tests.Infrastructure;
using CareManagement.Domain.CarePlans;
using CareManagement.Domain.Cases;
using Microsoft.Extensions.DependencyInjection;
using Case = CareManagement.Domain.Cases.Case;

namespace CareManagement.Api.Tests.Features;

/// <summary><c>GET /api/v1/cases/{id}/care-plan</c>: the plan in full, its version as ETag, and the 404s.</summary>
[Collection(CareManagementApiTestGroup.Name)]
public sealed class GetCarePlanTests(CareManagementApiFactory factory)
{
    private static CancellationToken CancellationToken => TestContext.Current.CancellationToken;

    [IntegrationFact]
    public async Task Get_OpenedCase_ReturnsTheActivePlanWithEveryMilestoneAndTheVersionOfThePlanRow()
    {
        using var client = factory.CreateClient(Personas.Cora);
        var discharged = CaseApi.Today.AddDays(-1);
        var (opened, _) = await CaseApi.OpenAsync(client, CaseApi.NewPatientRef(), discharged, "I50.9");

        using var response = await CarePlanApi.GetAsync(client, opened.Id);

        var (plan, etag) = await CarePlanApi.ShouldBePlanAsync(response);
        plan.Id.ShouldBe(opened.CarePlan.ShouldNotBeNull().Id);
        plan.CaseId.ShouldBe(opened.Id);
        (plan.TemplateCode, plan.TemplateVersion, plan.Status).ShouldBe(("heart-failure", 1, CarePlanStatus.Active));
        plan.ActivatedAt.ShouldNotBeNull();
        plan.EndedAt.ShouldBeNull();
        plan.CancellationReason.ShouldBeNull();
        plan.Milestones.Select(milestone => (milestone.Code, milestone.DueDate)).ShouldBe(
        [
            ("follow-up-call-48h", discharged.AddDays(2)),
            ("medication-reconciliation", discharged.AddDays(3)),
            ("daily-weight-monitoring", discharged.AddDays(3)),
            ("symptom-and-diet-education", discharged.AddDays(5)),
            ("cardiology-follow-up", discharged.AddDays(7)),
            ("thirty-day-review", discharged.AddDays(30)),
        ]);
        plan.Milestones.ShouldAllBe(milestone => milestone.Status == MilestoneStatus.Pending
            && milestone.BecameDueAt == null && milestone.ResolvedAt == null && milestone.CompletedBy == null && milestone.SkipReason == null);
        plan.Milestone("follow-up-call-48h").Kind.ShouldBe(MilestoneKind.PhoneCall);
        plan.Progress.ShouldBe(new(Total: 6, Pending: 6, Due: 0, Completed: 0, Skipped: 0, Missed: 0));

        // The plan's ETag is its own row's version, not the case's.
        var version = await CaseApi.ScalarAsync(factory.Database, "select xmin::text from care_plans where id = @id", plan.Id);
        etag.Tag.ShouldBe($"\"{version}\"");
        etag.IsWeak.ShouldBeFalse();
    }

    [IntegrationFact]
    public async Task Get_AsAClinician_ReturnsThePlan()
    {
        using var coordinator = factory.CreateClient(Personas.Cora);
        var (caseId, _, _) = await CarePlanApi.OpenAsync(coordinator);
        using var clinician = factory.CreateClient(Personas.DrLee);

        using var response = await CarePlanApi.GetAsync(clinician, caseId);

        (await CarePlanApi.ShouldBePlanAsync(response)).Plan.CaseId.ShouldBe(caseId);
    }

    [IntegrationFact]
    public async Task Get_UnknownCase_Returns404()
    {
        using var client = factory.CreateClient(Personas.Cora);
        var id = Guid.NewGuid();

        using var response = await CarePlanApi.GetAsync(client, id);

        var problem = await CaseApi.ShouldBeProblemAsync(response, HttpStatusCode.NotFound);
        problem.GetProperty("detail").GetString().ShouldBe($"Case {id} does not exist.");
    }

    [IntegrationFact]
    public async Task Get_CaseWithoutAPlan_Returns404()
    {
        // Intake always creates a plan, so this case is written past the API, as a future re-planning flow might leave it.
        Guid caseId;
        await using (var scope = factory.Services.CreateAsyncScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<CareManagementDbContext>();
            var now = DateTimeOffset.UtcNow;
            var @case = Case.Open(
                (PatientRef)PatientRef.Create(CaseApi.NewPatientRef()).Value!,
                (DiagnosisCode)DiagnosisCode.Create("J18.9").Value!,
                (DischargeDate)DischargeDate.Create(DateOnly.FromDateTime(now.UtcDateTime), now).Value!,
                now);
            db.Cases.Add(@case);
            await db.SaveChangesAsync(CancellationToken);
            caseId = @case.Id;
        }

        using var client = factory.CreateClient(Personas.Cora);
        using var response = await CarePlanApi.GetAsync(client, caseId);

        var problem = await CaseApi.ShouldBeProblemAsync(response, HttpStatusCode.NotFound);
        problem.GetProperty("detail").GetString().ShouldBe(string.Create(CultureInfo.InvariantCulture, $"Case {caseId} has no care plan."));
    }

    [IntegrationFact]
    public async Task Get_EmptyCaseId_Returns400()
    {
        using var client = factory.CreateClient(Personas.Cora);

        using var response = await CarePlanApi.GetAsync(client, Guid.Empty);

        (await CaseApi.ShouldBeValidationProblemAsync(response)).ShouldBe(["id"]);
    }
}
