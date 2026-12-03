using System.Net;
using System.Net.Http.Headers;
using CareBridge.BuildingBlocks.Testing.Auth;
using CareBridge.BuildingBlocks.Testing.Categories;
using CareManagement.Api.Tests.Infrastructure;
using CareManagement.Domain.CarePlans;
using CareManagement.Domain.Cases;

namespace CareManagement.Api.Tests.Features;

/// <summary>
/// <c>POST /api/v1/cases/{id}:transition</c>: every action, the transitions a status refuses (409), and optimistic
/// concurrency through <c>If-Match</c> (428 without it, 412 when stale).
/// </summary>
[Collection(CareManagementApiTestGroup.Name)]
public sealed class TransitionCaseTests(CareManagementApiFactory factory)
{
    private static CancellationToken CancellationToken => TestContext.Current.CancellationToken;

    [IntegrationFact]
    public async Task PutOnHold_ThenResume_MovesTheCaseAndKeepsThePlanActive()
    {
        using var client = factory.CreateClient(Personas.Cora);
        var (opened, etag) = await CaseApi.OpenAsync(client, CaseApi.NewPatientRef());

        using var held = await CaseApi.TransitionAsync(client, opened.Id, new { action = "putOnHold", reason = "  Staying with family until Monday. " }, etag);

        held.StatusCode.ShouldBe(HttpStatusCode.OK);
        var heldETag = held.Headers.ETag.ShouldNotBeNull();
        heldETag.ShouldNotBe(etag, "the version changes with every transition");
        var onHold = await CaseApi.ReadCaseAsync(held);
        onHold.Status.ShouldBe(CaseStatus.OnHold);
        onHold.HoldReason.ShouldBe("Staying with family until Monday.");
        onHold.CarePlan.ShouldNotBeNull().Status.ShouldBe(CarePlanStatus.Active);

        using var resumed = await CaseApi.TransitionAsync(client, opened.Id, new { action = "resume" }, heldETag);

        resumed.StatusCode.ShouldBe(HttpStatusCode.OK);
        var active = await CaseApi.ReadCaseAsync(resumed);
        active.Status.ShouldBe(CaseStatus.Active);
        active.HoldReason.ShouldBeNull();
        using var read = await CaseApi.GetCaseAsync(client, opened.Id);
        read.Headers.ETag.ShouldBe(resumed.Headers.ETag, "GET returns the ETag of the last change");
    }

    [IntegrationFact]
    public async Task Close_WithAnOutcome_ClosesTheCaseAndCancelsItsPlanInOneTransaction()
    {
        using var client = factory.CreateClient(Personas.Cora);
        var (opened, etag) = await CaseApi.OpenAsync(client, CaseApi.NewPatientRef());

        using var response = await CaseApi.TransitionAsync(client, opened.Id, new { action = "close", outcome = "patientDeclined" }, etag);

        response.StatusCode.ShouldBe(HttpStatusCode.OK);
        var closed = await CaseApi.ReadCaseAsync(response);
        closed.Status.ShouldBe(CaseStatus.Closed);
        closed.Outcome.ShouldBe(CaseOutcome.PatientDeclined);
        closed.EndedAt.ShouldNotBeNull();
        var plan = closed.CarePlan.ShouldNotBeNull();
        plan.Status.ShouldBe(CarePlanStatus.Canceled);
        plan.EndedAt.ShouldNotBeNull();
        (await CaseApi.ScalarAsync(factory.Database, """
            select count(distinct writer) from (
                select xmin::text as writer from cases where id = @id
                union all select xmin::text from care_plans where case_id = @id
            ) rows
            """, opened.Id)).ShouldBe(1L, "the case and its plan change in one transaction");
    }

    [IntegrationFact]
    public async Task MarkReadmitted_ActiveCase_EndsTheCaseAndCancelsItsPlan()
    {
        using var client = factory.CreateClient(Personas.Cora);
        var (opened, etag) = await CaseApi.OpenAsync(client, CaseApi.NewPatientRef());

        using var response = await CaseApi.TransitionAsync(client, opened.Id, new { action = "markReadmitted" }, etag);

        response.StatusCode.ShouldBe(HttpStatusCode.OK);
        var readmitted = await CaseApi.ReadCaseAsync(response);
        readmitted.Status.ShouldBe(CaseStatus.Readmitted);
        readmitted.Outcome.ShouldBeNull();
        readmitted.CarePlan.ShouldNotBeNull().Status.ShouldBe(CarePlanStatus.Canceled);
    }

    [IntegrationFact]
    public async Task Resume_ActiveCase_Returns409AndChangesNothing()
    {
        using var client = factory.CreateClient(Personas.Cora);
        var (opened, etag) = await CaseApi.OpenAsync(client, CaseApi.NewPatientRef());

        using var response = await CaseApi.TransitionAsync(client, opened.Id, new { action = "resume" }, etag);

        await CaseApi.ShouldBeProblemAsync(response, HttpStatusCode.Conflict);
        using var read = await CaseApi.GetCaseAsync(client, opened.Id);
        read.Headers.ETag.ShouldBe(etag);
    }

    [IntegrationFact]
    public async Task Close_ClosedCase_Returns409()
    {
        using var client = factory.CreateClient(Personas.Cora);
        var (opened, etag) = await CaseApi.OpenAsync(client, CaseApi.NewPatientRef());
        using var closed = await CaseApi.TransitionAsync(client, opened.Id, new { action = "close", outcome = "goalsMet" }, etag);
        closed.StatusCode.ShouldBe(HttpStatusCode.OK);

        using var again = await CaseApi.TransitionAsync(client, opened.Id, new { action = "close", outcome = "goalsMet" }, closed.Headers.ETag);

        await CaseApi.ShouldBeProblemAsync(again, HttpStatusCode.Conflict);
    }

    [IntegrationFact]
    public async Task Transition_WithoutIfMatch_Returns428()
    {
        using var client = factory.CreateClient(Personas.Cora);
        var (opened, _) = await CaseApi.OpenAsync(client, CaseApi.NewPatientRef());

        using var response = await CaseApi.TransitionAsync(client, opened.Id, new { action = "markReadmitted" }, ifMatch: null);

        await CaseApi.ShouldBeProblemAsync(response, (HttpStatusCode)428);
        (await CaseApi.ReadCaseAsync(await CaseApi.GetCaseAsync(client, opened.Id))).Status.ShouldBe(CaseStatus.Active);
    }

    [IntegrationFact]
    public async Task Transition_WithAStaleIfMatch_Returns412WithTheCurrentETag()
    {
        using var client = factory.CreateClient(Personas.Cora);
        var (opened, original) = await CaseApi.OpenAsync(client, CaseApi.NewPatientRef());
        using var held = await CaseApi.TransitionAsync(client, opened.Id, new { action = "putOnHold", reason = "Travelling." }, original);
        held.StatusCode.ShouldBe(HttpStatusCode.OK);

        // A second coordinator still holds the version from before the hold.
        using var stale = await CaseApi.TransitionAsync(client, opened.Id, new { action = "close", outcome = "goalsMet" }, original);

        await CaseApi.ShouldBeProblemAsync(stale, HttpStatusCode.PreconditionFailed);
        stale.Headers.ETag.ShouldBe(held.Headers.ETag);
        (await CaseApi.ReadCaseAsync(await CaseApi.GetCaseAsync(client, opened.Id))).Status.ShouldBe(CaseStatus.OnHold);
    }

    [IntegrationFact]
    public async Task Transition_WithAWeakOrUnparseableIfMatch_Returns412()
    {
        using var client = factory.CreateClient(Personas.Cora);
        var (opened, etag) = await CaseApi.OpenAsync(client, CaseApi.NewPatientRef());

        using var weak = await CaseApi.TransitionAsync(client, opened.Id, new { action = "markReadmitted" }, new EntityTagHeaderValue(etag.Tag, isWeak: true));

        await CaseApi.ShouldBeProblemAsync(weak, HttpStatusCode.PreconditionFailed);
    }

    [IntegrationFact]
    public async Task Transition_WithIfMatchAny_AppliesTheChange()
    {
        using var client = factory.CreateClient(Personas.Cora);
        var (opened, _) = await CaseApi.OpenAsync(client, CaseApi.NewPatientRef());

        using var response = await CaseApi.TransitionAsync(client, opened.Id, new { action = "markReadmitted" }, EntityTagHeaderValue.Any);

        response.StatusCode.ShouldBe(HttpStatusCode.OK);
    }

    [IntegrationFact]
    public async Task Transition_UnknownCase_Returns404()
    {
        using var client = factory.CreateClient(Personas.Cora);

        using var response = await CaseApi.TransitionAsync(client, Guid.NewGuid(), new { action = "resume" }, new EntityTagHeaderValue("\"1\""));

        await CaseApi.ShouldBeProblemAsync(response, HttpStatusCode.NotFound);
    }

    public static TheoryData<string, string, string> InvalidRequests => new()
    {
        // scenario, request body (JSON), the field that is refused
        { "no action", """{}""", "action" },
        { "unknown action", """{"action":"reopen"}""", "action" },
        { "hold without a reason", """{"action":"putOnHold"}""", "reason" },
        { "hold with a blank reason", """{"action":"putOnHold","reason":"   "}""", "reason" },
        { "reason on another action", """{"action":"resume","reason":"Because."}""", "reason" },
        { "close without an outcome", """{"action":"close"}""", "outcome" },
        { "close with an unknown outcome", """{"action":"close","outcome":"cured"}""", "outcome" },
        { "outcome on another action", """{"action":"markReadmitted","outcome":"goalsMet"}""", "outcome" },
    };

    [IntegrationTheory]
    [MemberData(nameof(InvalidRequests))]
    public async Task Transition_InvalidBody_Returns400NamingTheField(string scenario, string body, string field)
    {
        using var client = factory.CreateClient(Personas.Cora);
        var (opened, etag) = await CaseApi.OpenAsync(client, CaseApi.NewPatientRef());

        using var response = await CaseApi.TransitionAsync(client, opened.Id, new RawJson(body), etag);

        (await CaseApi.ShouldBeValidationProblemAsync(response)).ShouldBe([field], scenario);
    }
}
