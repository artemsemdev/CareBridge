using System.Net;
using CareBridge.BuildingBlocks.Testing.Auth;
using CareBridge.BuildingBlocks.Testing.Categories;
using CareManagement.Api.Tests.Infrastructure;
using CareManagement.Domain.CarePlans;

namespace CareManagement.Api.Tests.Features;

/// <summary>
/// <c>POST /api/v1/cases/{id}/care-plan/milestones/{milestoneId}:skip</c>: skipping with a reason, the reason rules,
/// skipping twice, and optimistic concurrency.
/// </summary>
[Collection(CareManagementApiTestGroup.Name)]
public sealed class SkipMilestoneTests(CareManagementApiFactory factory)
{
    private const string Education = "symptom-and-diet-education";

    [IntegrationFact]
    public async Task Skip_WithAReason_SkipsTheMilestoneAndKeepsTheTrimmedReason()
    {
        using var client = factory.CreateClient(Personas.DrLee);
        using var coordinator = factory.CreateClient(Personas.Cora);
        var (caseId, plan, etag) = await CarePlanApi.OpenAsync(coordinator);

        using var response = await CarePlanApi.SkipAsync(
            client, caseId, plan.Milestone(Education).Id, etag, new { reason = "  Education was given on the ward before discharge. " });

        var (skipped, newETag) = await CarePlanApi.ShouldBePlanAsync(response);
        newETag.ShouldNotBe(etag);
        var milestone = skipped.Milestone(Education);
        milestone.Status.ShouldBe(MilestoneStatus.Skipped);
        milestone.SkipReason.ShouldBe("Education was given on the ward before discharge.");
        milestone.ResolvedAt.ShouldNotBeNull();
        milestone.CompletedBy.ShouldBeNull();
        skipped.Progress.Skipped.ShouldBe(1);
        skipped.Status.ShouldBe(CarePlanStatus.Active);
    }

    [IntegrationFact]
    public async Task Skip_ASkippedMilestone_Returns409()
    {
        using var client = factory.CreateClient(Personas.Cora);
        var (caseId, plan, etag) = await CarePlanApi.OpenAsync(client);
        using var first = await CarePlanApi.SkipAsync(client, caseId, plan.Milestone(Education).Id, etag, new { reason = "Not needed." });
        var (_, skippedETag) = await CarePlanApi.ShouldBePlanAsync(first);

        using var again = await CarePlanApi.SkipAsync(client, caseId, plan.Milestone(Education).Id, skippedETag, new { reason = "Not needed." });

        await CaseApi.ShouldBeProblemAsync(again, HttpStatusCode.Conflict);
    }

    [IntegrationFact]
    public async Task Skip_ACompletedMilestone_Returns409()
    {
        using var client = factory.CreateClient(Personas.Cora);
        var (caseId, plan, etag) = await CarePlanApi.OpenAsync(client);
        using var completed = await CarePlanApi.CompleteAsync(client, caseId, plan.Milestone(Education).Id, etag);
        var (_, completedETag) = await CarePlanApi.ShouldBePlanAsync(completed);

        using var response = await CarePlanApi.SkipAsync(client, caseId, plan.Milestone(Education).Id, completedETag, new { reason = "Changed my mind." });

        await CaseApi.ShouldBeProblemAsync(response, HttpStatusCode.Conflict);
    }

    [IntegrationFact]
    public async Task Skip_WithAStaleIfMatch_Returns412EvenIfTheMilestoneWasSkipped()
    {
        using var client = factory.CreateClient(Personas.Cora);
        var (caseId, plan, original) = await CarePlanApi.OpenAsync(client);
        using var first = await CarePlanApi.SkipAsync(client, caseId, plan.Milestone(Education).Id, original, new { reason = "Not needed." });
        var (_, current) = await CarePlanApi.ShouldBePlanAsync(first);

        using var stale = await CarePlanApi.SkipAsync(client, caseId, plan.Milestone(Education).Id, original, new { reason = "Not needed." });

        await CaseApi.ShouldBeProblemAsync(stale, HttpStatusCode.PreconditionFailed);
        stale.Headers.ETag.ShouldBe(current);
    }

    [IntegrationFact]
    public async Task Skip_WithoutIfMatch_Returns428()
    {
        using var client = factory.CreateClient(Personas.Cora);
        var (caseId, plan, _) = await CarePlanApi.OpenAsync(client);

        using var response = await CarePlanApi.SkipAsync(client, caseId, plan.Milestone(Education).Id, ifMatch: null, new { reason = "Not needed." });

        await CaseApi.ShouldBeProblemAsync(response, (HttpStatusCode)428);
    }

    [IntegrationFact]
    public async Task Skip_UnknownMilestone_Returns404()
    {
        using var client = factory.CreateClient(Personas.Cora);
        var (caseId, _, etag) = await CarePlanApi.OpenAsync(client);

        using var response = await CarePlanApi.SkipAsync(client, caseId, Guid.NewGuid(), etag, new { reason = "Not needed." });

        await CaseApi.ShouldBeProblemAsync(response, HttpStatusCode.NotFound);
    }

    public static TheoryData<string, string> InvalidReasons => new()
    {
        // scenario, request body (JSON)
        { "no reason", """{}""" },
        { "a null reason", """{"reason":null}""" },
        { "a blank reason", """{"reason":"   "}""" },
        { "a reason over 500 characters", $$"""{"reason":"{{new string('x', 501)}}"}""" },
    };

    [IntegrationTheory]
    [MemberData(nameof(InvalidReasons))]
    public async Task Skip_WithoutAValidReason_Returns400NamingTheReason(string scenario, string body)
    {
        using var client = factory.CreateClient(Personas.Cora);
        var (caseId, plan, etag) = await CarePlanApi.OpenAsync(client);

        using var response = await CarePlanApi.SkipAsync(client, caseId, plan.Milestone(Education).Id, etag, new RawJson(body));

        (await CaseApi.ShouldBeValidationProblemAsync(response)).ShouldBe(["reason"], scenario);
        (await CarePlanApi.ReadCurrentAsync(client, caseId)).Plan.Milestone(Education).Status.ShouldBe(MilestoneStatus.Pending);
    }

    [IntegrationFact]
    public async Task Skip_WithoutABody_Returns400()
    {
        using var client = factory.CreateClient(Personas.Cora);
        var (caseId, plan, etag) = await CarePlanApi.OpenAsync(client);

        using var response = await CarePlanApi.SkipAsync(client, caseId, plan.Milestone(Education).Id, etag, body: null);

        await CaseApi.ShouldBeProblemAsync(response, HttpStatusCode.BadRequest);
    }
}
