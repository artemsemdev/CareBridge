using System.Net;
using System.Net.Http.Headers;
using CareBridge.BuildingBlocks.Testing.Auth;
using CareBridge.BuildingBlocks.Testing.Categories;
using CareManagement.Api.Tests.Infrastructure;
using CareManagement.Domain.CarePlans;

namespace CareManagement.Api.Tests.Features;

/// <summary>
/// <c>POST /api/v1/cases/{id}/care-plan/milestones/{milestoneId}:complete</c>: the completion and its source, idempotent
/// re-completion, the refusals (404, 409, 400), optimistic concurrency on the plan's ETag (428, 412, a concurrent change
/// to another milestone) and the plan completing itself through the API.
/// </summary>
[Collection(CareManagementApiTestGroup.Name)]
public sealed class CompleteMilestoneTests(CareManagementApiFactory factory)
{
    private const string Call = "follow-up-call-48h";
    private const string Reconciliation = "medication-reconciliation";

    private static CancellationToken CancellationToken => TestContext.Current.CancellationToken;

    [IntegrationFact]
    public async Task Complete_WithoutABody_CompletesTheMilestoneManuallyAndChangesThePlansVersion()
    {
        using var client = factory.CreateClient(Personas.Cora);
        var (caseId, plan, etag) = await CarePlanApi.OpenAsync(client);
        var call = plan.Milestone(Call);

        using var response = await CarePlanApi.CompleteAsync(client, caseId, call.Id, etag);

        var (completed, newETag) = await CarePlanApi.ShouldBePlanAsync(response);
        newETag.ShouldNotBe(etag, "a milestone change is a change of the plan");
        var milestone = completed.Milestone(Call);
        milestone.Status.ShouldBe(MilestoneStatus.Completed);
        milestone.ResolvedAt.ShouldNotBeNull();
        milestone.CompletedBy.ShouldNotBeNull().Kind.ShouldBe(MilestoneSourceKind.Manual);
        milestone.CompletedBy.ReferenceId.ShouldBeNull();
        completed.Status.ShouldBe(CarePlanStatus.Active);
        completed.Progress.ShouldBe(new(Total: 6, Pending: 5, Due: 0, Completed: 1, Skipped: 0, Missed: 0));

        var (read, readETag) = await CarePlanApi.ReadCurrentAsync(client, caseId);
        readETag.ShouldBe(newETag, "GET returns the ETag of the last change");
        read.Milestone(Call).Status.ShouldBe(MilestoneStatus.Completed);
        (await CaseApi.ScalarAsync(factory.Database, "select updated_by from care_plans where id = @id", plan.Id))
            .ShouldBe(Personas.Cora.Subject, "the plan's row is updated with its milestone, by the caller");
    }

    [IntegrationTheory]
    [InlineData("task", MilestoneSourceKind.Task)]
    [InlineData("appointment", MilestoneSourceKind.Appointment)]
    public async Task Complete_WithATaskOrAppointment_RecordsItAsTheSource(string source, MilestoneSourceKind kind)
    {
        using var client = factory.CreateClient(Personas.DrLee);
        using var coordinator = factory.CreateClient(Personas.Cora);
        var (caseId, plan, etag) = await CarePlanApi.OpenAsync(coordinator);
        var referenceId = Guid.NewGuid();

        using var response = await CarePlanApi.CompleteAsync(client, caseId, plan.Milestone(Call).Id, etag, new { source, referenceId });

        var completedBy = (await CarePlanApi.ShouldBePlanAsync(response)).Plan.Milestone(Call).CompletedBy.ShouldNotBeNull();
        (completedBy.Kind, completedBy.ReferenceId).ShouldBe((kind, referenceId));
    }

    [IntegrationFact]
    public async Task Complete_AnAlreadyCompletedMilestone_Returns200AndChangesNothing()
    {
        using var client = factory.CreateClient(Personas.Cora);
        var (caseId, plan, etag) = await CarePlanApi.OpenAsync(client);
        using var first = await CarePlanApi.CompleteAsync(client, caseId, plan.Milestone(Call).Id, etag);
        var (completed, completedETag) = await CarePlanApi.ShouldBePlanAsync(first);

        using var again = await CarePlanApi.CompleteAsync(
            client, caseId, plan.Milestone(Call).Id, completedETag, new { source = "appointment", referenceId = Guid.NewGuid() });

        var (repeated, repeatedETag) = await CarePlanApi.ShouldBePlanAsync(again);
        repeatedETag.ShouldBe(completedETag, "nothing was saved");
        repeated.Milestone(Call).ShouldBe(completed.Milestone(Call), "the first completion's source and time stay");
    }

    [IntegrationFact]
    public async Task Complete_AnAlreadyCompletedMilestoneWithAStaleIfMatch_Returns200WithTheCurrentPlan()
    {
        // A client that lost the response of its completion retries with the ETag it had: RFC 9110 lets the server
        // answer 2xx instead of 412 when the change has evidently been made already.
        using var client = factory.CreateClient(Personas.Cora);
        var (caseId, plan, original) = await CarePlanApi.OpenAsync(client);
        using var first = await CarePlanApi.CompleteAsync(client, caseId, plan.Milestone(Call).Id, original);
        var (_, current) = await CarePlanApi.ShouldBePlanAsync(first);

        using var retry = await CarePlanApi.CompleteAsync(client, caseId, plan.Milestone(Call).Id, original);

        var (retried, retriedETag) = await CarePlanApi.ShouldBePlanAsync(retry);
        retriedETag.ShouldBe(current);
        retried.Milestone(Call).Status.ShouldBe(MilestoneStatus.Completed);
    }

    [IntegrationFact]
    public async Task Complete_ASkippedMilestone_Returns409()
    {
        using var client = factory.CreateClient(Personas.Cora);
        var (caseId, plan, etag) = await CarePlanApi.OpenAsync(client);
        using var skipped = await CarePlanApi.SkipAsync(client, caseId, plan.Milestone(Call).Id, etag, new { reason = "Reached by the clinic." });
        var (_, skippedETag) = await CarePlanApi.ShouldBePlanAsync(skipped);

        using var response = await CarePlanApi.CompleteAsync(client, caseId, plan.Milestone(Call).Id, skippedETag);

        var problem = await CaseApi.ShouldBeProblemAsync(response, HttpStatusCode.Conflict);
        problem.GetProperty("detail").GetString().ShouldBe($"Milestone {plan.Milestone(Call).Id} is Skipped; Complete is not allowed in that status.");
    }

    [IntegrationFact]
    public async Task Complete_OnAPlanCanceledWithItsCase_Returns409()
    {
        using var client = factory.CreateClient(Personas.Cora);
        var (opened, caseETag) = await CaseApi.OpenAsync(client, CaseApi.NewPatientRef());
        using var closed = await CaseApi.TransitionAsync(client, opened.Id, new { action = "close", outcome = "patientDeclined" }, caseETag);
        closed.StatusCode.ShouldBe(HttpStatusCode.OK);
        var (plan, etag) = await CarePlanApi.ReadCurrentAsync(client, opened.Id);
        plan.Status.ShouldBe(CarePlanStatus.Canceled);
        plan.CancellationReason.ShouldBe("The case was closed.");

        using var response = await CarePlanApi.CompleteAsync(client, opened.Id, plan.Milestone(Call).Id, etag);

        var problem = await CaseApi.ShouldBeProblemAsync(response, HttpStatusCode.Conflict);
        problem.GetProperty("detail").GetString().ShouldBe($"CarePlan {plan.Id} is Canceled; CompleteMilestone is not allowed in that status.");
    }

    [IntegrationFact]
    public async Task Complete_UnknownMilestone_Returns404()
    {
        using var client = factory.CreateClient(Personas.Cora);
        var (caseId, _, etag) = await CarePlanApi.OpenAsync(client);
        var unknown = Guid.NewGuid();

        using var response = await CarePlanApi.CompleteAsync(client, caseId, unknown, etag);

        var problem = await CaseApi.ShouldBeProblemAsync(response, HttpStatusCode.NotFound);
        problem.GetProperty("detail").GetString().ShouldBe($"Milestone {unknown} does not exist.");
    }

    [IntegrationFact]
    public async Task Complete_AMilestoneOfAnotherCasesPlan_Returns404()
    {
        using var client = factory.CreateClient(Personas.Cora);
        var (caseId, _, etag) = await CarePlanApi.OpenAsync(client);
        var (_, otherPlan, _) = await CarePlanApi.OpenAsync(client);

        using var response = await CarePlanApi.CompleteAsync(client, caseId, otherPlan.Milestone(Call).Id, etag);

        await CaseApi.ShouldBeProblemAsync(response, HttpStatusCode.NotFound);
        (await CarePlanApi.ReadCurrentAsync(client, caseId)).Plan.Statuses().Values.ShouldAllBe(status => status == MilestoneStatus.Pending);
    }

    [IntegrationFact]
    public async Task Complete_UnknownCase_Returns404()
    {
        using var client = factory.CreateClient(Personas.Cora);
        var unknown = Guid.NewGuid();

        using var response = await CarePlanApi.CompleteAsync(client, unknown, Guid.NewGuid(), new EntityTagHeaderValue("\"1\""));

        var problem = await CaseApi.ShouldBeProblemAsync(response, HttpStatusCode.NotFound);
        problem.GetProperty("detail").GetString().ShouldBe($"Case {unknown} does not exist.");
    }

    [IntegrationFact]
    public async Task Complete_WithoutIfMatch_Returns428AndChangesNothing()
    {
        using var client = factory.CreateClient(Personas.Cora);
        var (caseId, plan, etag) = await CarePlanApi.OpenAsync(client);

        using var response = await CarePlanApi.CompleteAsync(client, caseId, plan.Milestone(Call).Id, ifMatch: null);

        await CaseApi.ShouldBeProblemAsync(response, (HttpStatusCode)428);
        (await CarePlanApi.ReadCurrentAsync(client, caseId)).ETag.ShouldBe(etag);
    }

    [IntegrationFact]
    public async Task Complete_WithAStaleIfMatch_Returns412WithTheCurrentETag()
    {
        using var client = factory.CreateClient(Personas.Cora);
        var (caseId, plan, original) = await CarePlanApi.OpenAsync(client);
        using var first = await CarePlanApi.CompleteAsync(client, caseId, plan.Milestone(Call).Id, original);
        var (_, current) = await CarePlanApi.ShouldBePlanAsync(first);

        // A second coordinator still holds the version from before the first completion.
        using var stale = await CarePlanApi.CompleteAsync(client, caseId, plan.Milestone(Reconciliation).Id, original);

        await CaseApi.ShouldBeProblemAsync(stale, HttpStatusCode.PreconditionFailed);
        stale.Headers.ETag.ShouldBe(current);
        (await CarePlanApi.ReadCurrentAsync(client, caseId)).Plan.Milestone(Reconciliation).Status.ShouldBe(MilestoneStatus.Pending);
    }

    [IntegrationFact]
    public async Task Complete_TwoMilestonesConcurrentlyWithTheSameETag_OneGets412AndItsRetryWithTheNewETagSucceeds()
    {
        using var client = factory.CreateClient(Personas.Cora);
        var (caseId, plan, etag) = await CarePlanApi.OpenAsync(client);
        var milestones = new[] { plan.Milestone(Call).Id, plan.Milestone(Reconciliation).Id };

        // Both requests carry the same version. Whether the second one fails the If-Match check or the conditional save
        // (both update the plan's row), exactly one of them wins.
        var responses = await Task.WhenAll(milestones.Select(id => CarePlanApi.CompleteAsync(client, caseId, id, etag)));
        try
        {
            responses.Select(response => response.StatusCode)
                .ShouldBe([HttpStatusCode.OK, HttpStatusCode.PreconditionFailed], ignoreOrder: true);
            var loser = Array.FindIndex(responses, response => response.StatusCode == HttpStatusCode.PreconditionFailed);
            var winner = responses[1 - loser];
            responses[loser].Headers.ETag.ShouldBe(winner.Headers.ETag, "the 412 names the version the winner wrote");

            using var retry = await CarePlanApi.CompleteAsync(client, caseId, milestones[loser], responses[loser].Headers.ETag);

            var (retried, _) = await CarePlanApi.ShouldBePlanAsync(retry);
            retried.Milestone(Call).Status.ShouldBe(MilestoneStatus.Completed);
            retried.Milestone(Reconciliation).Status.ShouldBe(MilestoneStatus.Completed);
            retried.Progress.Completed.ShouldBe(2);
        }
        finally
        {
            foreach (var response in responses)
            {
                response.Dispose();
            }
        }
    }

    [IntegrationFact]
    public async Task ResolvingTheLastOpenMilestone_CompletesThePlan()
    {
        using var client = factory.CreateClient(Personas.Cora);
        var (caseId, plan, etag) = await CarePlanApi.OpenAsync(client);

        // Every milestone but the last: completed or skipped, alternately; the plan stays active.
        foreach (var (milestone, index) in plan.Milestones.SkipLast(1).Select((milestone, index) => (milestone, index)))
        {
            using var response = index % 2 == 0
                ? await CarePlanApi.CompleteAsync(client, caseId, milestone.Id, etag)
                : await CarePlanApi.SkipAsync(client, caseId, milestone.Id, etag, new { reason = "Covered at the clinic visit." });
            var (changed, changedETag) = await CarePlanApi.ShouldBePlanAsync(response);
            changed.Status.ShouldBe(CarePlanStatus.Active);
            etag = changedETag;
        }

        using var last = await CarePlanApi.CompleteAsync(client, caseId, plan.Milestones[^1].Id, etag);

        var (completed, completedETag) = await CarePlanApi.ShouldBePlanAsync(last);
        completed.Status.ShouldBe(CarePlanStatus.Completed);
        completed.EndedAt.ShouldNotBeNull();
        completed.Progress.ShouldBe(new(Total: 6, Pending: 0, Due: 0, Completed: 4, Skipped: 2, Missed: 0));
        (await CaseApi.ScalarAsync(factory.Database, "select status from care_plans where id = @id", plan.Id)).ShouldBe("Completed");

        // Completion stays idempotent on a completed plan; any other change is refused.
        using var again = await CarePlanApi.CompleteAsync(client, caseId, plan.Milestones[^1].Id, completedETag);
        (await CarePlanApi.ShouldBePlanAsync(again)).Plan.Status.ShouldBe(CarePlanStatus.Completed);
        using var skip = await CarePlanApi.SkipAsync(client, caseId, plan.Milestones[^1].Id, completedETag, new { reason = "Too late." });
        await CaseApi.ShouldBeProblemAsync(skip, HttpStatusCode.Conflict);
    }

    public static TheoryData<string, string, string> InvalidRequests => new()
    {
        // scenario, request body (JSON), the field that is refused
        { "unknown source", """{"source":"phone"}""", "source" },
        { "task without a reference", """{"source":"task"}""", "referenceId" },
        { "appointment with an empty reference", """{"source":"appointment","referenceId":"00000000-0000-0000-0000-000000000000"}""", "referenceId" },
        { "manual with a reference", """{"source":"manual","referenceId":"019ae0d4-5c6a-7b21-9d3e-4f5a6b7c8d90"}""", "referenceId" },
        { "a reference without a source", """{"referenceId":"019ae0d4-5c6a-7b21-9d3e-4f5a6b7c8d90"}""", "referenceId" },
    };

    [IntegrationTheory]
    [MemberData(nameof(InvalidRequests))]
    public async Task Complete_InvalidBody_Returns400NamingTheField(string scenario, string body, string field)
    {
        using var client = factory.CreateClient(Personas.Cora);
        var (caseId, plan, etag) = await CarePlanApi.OpenAsync(client);

        using var response = await CarePlanApi.CompleteAsync(client, caseId, plan.Milestone(Call).Id, etag, new RawJson(body));

        (await CaseApi.ShouldBeValidationProblemAsync(response)).ShouldBe([field], scenario);
    }

    [IntegrationFact]
    public async Task Complete_AnEmptyJsonObject_IsAManualCompletion()
    {
        using var client = factory.CreateClient(Personas.Cora);
        var (caseId, plan, etag) = await CarePlanApi.OpenAsync(client);

        using var response = await CarePlanApi.CompleteAsync(client, caseId, plan.Milestone(Call).Id, etag, new RawJson("{}"));

        (await CarePlanApi.ShouldBePlanAsync(response)).Plan.Milestone(Call).CompletedBy.ShouldNotBeNull().Kind.ShouldBe(MilestoneSourceKind.Manual);
    }

    [IntegrationFact]
    public async Task Complete_EmptyMilestoneId_Returns400()
    {
        using var client = factory.CreateClient(Personas.Cora);
        var (caseId, _, etag) = await CarePlanApi.OpenAsync(client);

        using var response = await CarePlanApi.CompleteAsync(client, caseId, Guid.Empty, etag);

        (await CaseApi.ShouldBeValidationProblemAsync(response)).ShouldBe(["milestoneId"]);
    }
}
