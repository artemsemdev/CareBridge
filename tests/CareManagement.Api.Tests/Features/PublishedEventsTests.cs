using System.Net;
using CareBridge.BuildingBlocks.Testing.Auth;
using CareBridge.BuildingBlocks.Testing.Categories;
using CareManagement.Api.Features.AdvanceMilestones;
using CareManagement.Api.Tests.Infrastructure;
using Microsoft.Extensions.DependencyInjection;
using Published = CareManagement.Contracts;

namespace CareManagement.Api.Tests.Features;

/// <summary>
/// Which integration events each use case stages in the outbox (#65): intake, case transitions, milestone completion and
/// skipping, and the scheduler. Commands that change nothing or are refused publish nothing. The transport is stubbed;
/// CareManagement.Integration.Tests delivers the same events through the Service Bus emulator.
/// </summary>
[Collection(CareManagementApiTestGroup.Name)]
public sealed class PublishedEventsTests(CareManagementApiFactory factory)
{
    private const string Call = "follow-up-call-48h";

    [IntegrationFact]
    public async Task Intake_PublishesCaseOpened_TheActivation_AndThePlanWithItsMilestones()
    {
        using var client = factory.CreateClient(Personas.Cora);
        var discharged = CaseApi.Today.AddDays(-1);

        var ((opened, _), session) = await factory.TrackAsync(() => CaseApi.OpenAsync(client, CaseApi.NewPatientRef(), discharged));

        // Each event goes to its own topic, so the senders may hand them over in any order.
        var events = session.SentEvents().Where(e => CaseIdOf(e) == opened.Id).ToList();
        events.Select(e => e.GetType()).ShouldBe(
            [typeof(Published.CaseOpened), typeof(Published.CaseStatusChanged), typeof(Published.CarePlanActivated)], ignoreOrder: true);
        events.OfType<Published.CaseOpened>().Single().ShouldBe(new Published.CaseOpened(opened.Id, discharged, opened.OpenedAt));
        events.OfType<Published.CaseStatusChanged>().Single()
            .ShouldBe(new Published.CaseStatusChanged(opened.Id, Published.CaseStatus.Active, Published.CaseStatus.Open, opened.OpenedAt));

        var (plan, _) = await CarePlanApi.ReadCurrentAsync(client, opened.Id);
        var activated = events.OfType<Published.CarePlanActivated>().Single();
        activated.CarePlanId.ShouldBe(plan.Id);
        activated.TemplateCode.ShouldBe(plan.TemplateCode);
        activated.Milestones.Select(m => (m.MilestoneId, m.MilestoneCode, m.DueOn))
            .ShouldBe(plan.Milestones.Select(m => (m.Id, m.Code, m.DueDate)));
    }

    [IntegrationFact]
    public async Task Transitions_PublishCaseStatusChanged_AndARefusedOnePublishesNothing()
    {
        using var client = factory.CreateClient(Personas.Cora);
        var (opened, etag) = await CaseApi.OpenAsync(client, CaseApi.NewPatientRef());

        var (onHold, session) = await factory.TrackAsync(() => CaseApi.TransitionAsync(client, opened.Id, new { action = "putOnHold", reason = "Synthetic reason" }, etag));
        onHold.StatusCode.ShouldBe(HttpStatusCode.OK);
        session.SentEvents<Published.CaseStatusChanged>().ShouldHaveSingleItem()
            .ShouldBe(new Published.CaseStatusChanged(opened.Id, Published.CaseStatus.OnHold, Published.CaseStatus.Active, (await CaseApi.ReadCaseAsync(onHold)).StatusChangedAt));

        var (refused, refusedSession) = await factory.TrackAsync(() => CaseApi.TransitionAsync(client, opened.Id, new { action = "putOnHold", reason = "Again" }, onHold.Headers.ETag));
        refused.StatusCode.ShouldBe(HttpStatusCode.Conflict);
        refusedSession.SentEvents().ShouldBeEmpty();

        var (closed, closedSession) = await factory.TrackAsync(() => CaseApi.TransitionAsync(client, opened.Id, new { action = "close", outcome = "goalsMet" }, onHold.Headers.ETag));
        closed.StatusCode.ShouldBe(HttpStatusCode.OK);
        var change = closedSession.SentEvents().ShouldHaveSingleItem().ShouldBeOfType<Published.CaseStatusChanged>();
        (change.Status, change.PreviousStatus).ShouldBe((Published.CaseStatus.Closed, Published.CaseStatus.OnHold));
    }

    [IntegrationFact]
    public async Task CompletingAMilestone_PublishesMilestoneCompletedOnce()
    {
        using var client = factory.CreateClient(Personas.Cora);
        var (caseId, plan, etag) = await CarePlanApi.OpenAsync(client);
        var call = plan.Milestone(Call);

        var (completed, session) = await factory.TrackAsync(() => CarePlanApi.CompleteAsync(client, caseId, call.Id, etag));
        var (after, afterETag) = await CarePlanApi.ShouldBePlanAsync(completed);

        session.SentEvents().ShouldHaveSingleItem().ShouldBe(new Published.MilestoneCompleted(
            call.Id, plan.Id, caseId, Call, Published.MilestoneCompletionSource.Manual, after.Milestone(Call).ResolvedAt.ShouldNotBeNull()));

        var (again, againSession) = await factory.TrackAsync(() => CarePlanApi.CompleteAsync(client, caseId, call.Id, afterETag));
        again.StatusCode.ShouldBe(HttpStatusCode.OK);
        againSession.SentEvents().ShouldBeEmpty("completing a completed milestone changes nothing");
    }

    [IntegrationFact]
    public async Task SkippingAMilestone_PublishesMilestoneSkipped()
    {
        using var client = factory.CreateClient(Personas.Cora);
        var (caseId, plan, etag) = await CarePlanApi.OpenAsync(client);
        var call = plan.Milestone(Call);

        var (skipped, session) = await factory.TrackAsync(() => CarePlanApi.SkipAsync(client, caseId, call.Id, etag, new { reason = "Synthetic: not applicable" }));
        var (after, _) = await CarePlanApi.ShouldBePlanAsync(skipped);

        session.SentEvents().ShouldHaveSingleItem()
            .ShouldBe(new Published.MilestoneSkipped(call.Id, plan.Id, caseId, Call, after.Milestone(Call).ResolvedAt.ShouldNotBeNull()));
    }

    [IntegrationFact]
    public async Task TheScheduler_PublishesMilestoneMissed_ForEachMissedMilestone_AndNothingForDue()
    {
        using var client = factory.CreateClient(Personas.Cora);
        var discharged = CaseApi.Today.AddDays(-1);
        var (caseId, plan, _) = await CarePlanApi.OpenAsync(client, discharged);
        var call = plan.Milestone(Call);
        var scheduler = factory.Services.GetRequiredService<MilestoneScheduler>();
        var dueDate = call.DueDate;

        var (_, dueSession) = await factory.TrackAsync(() => scheduler.RunOnceAsync(At(dueDate), TestContext.Current.CancellationToken));
        dueSession.SentEvents().Where(e => CaseIdOf(e) == caseId).ShouldBeEmpty("a milestone that only became due publishes nothing");

        var missedAt = At(dueDate.AddDays(30));
        var (_, missedSession) = await factory.TrackAsync(() => scheduler.RunOnceAsync(missedAt, TestContext.Current.CancellationToken));

        var (after, _) = await CarePlanApi.ReadCurrentAsync(client, caseId);
        var missed = missedSession.SentEvents<Published.MilestoneMissed>().Where(e => e.CaseId == caseId).ToList();
        missed.Select(e => e.MilestoneId).ShouldBe(
            after.Milestones.Where(m => m.Status == Domain.CarePlans.MilestoneStatus.Missed).Select(m => m.Id), ignoreOrder: true);
        missed.ShouldContain(new Published.MilestoneMissed(call.Id, plan.Id, caseId, Call, dueDate, missedAt));
    }

    private static DateTimeOffset At(DateOnly date) => new(date.ToDateTime(new TimeOnly(12, 0)), TimeSpan.Zero);

    private static Guid? CaseIdOf(object integrationEvent) => integrationEvent switch
    {
        Published.CaseOpened e => e.CaseId,
        Published.CaseStatusChanged e => e.CaseId,
        Published.CarePlanActivated e => e.CaseId,
        Published.MilestoneCompleted e => e.CaseId,
        Published.MilestoneSkipped e => e.CaseId,
        Published.MilestoneMissed e => e.CaseId,
        _ => null,
    };
}
