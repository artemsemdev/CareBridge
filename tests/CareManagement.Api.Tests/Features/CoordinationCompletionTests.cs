using System.Net;
using CareBridge.BuildingBlocks.Testing.Auth;
using CareBridge.BuildingBlocks.Testing.Categories;
using CareManagement.Api.Features.AdvanceMilestones;
using CareManagement.Api.Features.Shared;
using CareManagement.Api.Tests.Infrastructure;
using CareManagement.Domain.CarePlans;
using Coordination.Contracts;
using Microsoft.Extensions.DependencyInjection;
using Published = CareManagement.Contracts;

namespace CareManagement.Api.Tests.Features;

/// <summary>
/// The Wolverine handlers for coordination's <see cref="TaskCompleted"/> and <see cref="AppointmentCompleted"/> (#65),
/// invoked in the API host as if the events had arrived: the milestone is completed with the task or appointment as its
/// source and <c>milestone-completed</c> is published; a milestone the scheduler marked missed is completed late (#79),
/// also in a plan that completed when it was missed; a second completion, an event without a milestone, an unknown
/// milestone, another case's milestone, a skipped milestone and a canceled plan change and publish nothing, and none of
/// them fails (no poison loop). CareManagement.Integration.Tests delivers the events through the Service Bus emulator
/// and the inbox.
/// </summary>
[Collection(CareManagementApiTestGroup.Name)]
public sealed class CoordinationCompletionTests(CareManagementApiFactory factory)
{
    private const string Call = "follow-up-call-48h";
    private const string Cardiology = "cardiology-follow-up";

    [IntegrationFact]
    public async Task TaskCompleted_ForAMilestone_CompletesItWithTheTask_AndPublishesMilestoneCompleted()
    {
        using var client = factory.CreateClient(Personas.Cora);
        var (caseId, plan, _) = await CarePlanApi.OpenAsync(client);
        var call = plan.Milestone(Call);
        var taskId = Guid.CreateVersion7();

        var session = await factory.HandleAsync(new TaskCompleted(taskId, caseId, Guid.CreateVersion7(), DateTimeOffset.UtcNow, MilestoneId: call.Id));

        var (after, _) = await CarePlanApi.ReadCurrentAsync(client, caseId);
        var completed = after.Milestone(Call);
        completed.Status.ShouldBe(MilestoneStatus.Completed);
        completed.CompletedBy.ShouldBe(new MilestoneSourceResponse(MilestoneSourceKind.Task, taskId));
        session.SentEvents().ShouldHaveSingleItem().ShouldBe(new Published.MilestoneCompleted(
            call.Id, plan.Id, caseId, Call, Published.MilestoneCompletionSource.Task, completed.ResolvedAt.ShouldNotBeNull(), TaskId: taskId));
    }

    [IntegrationFact]
    public async Task TaskCompleted_Twice_CompletesOnce_AndPublishesOnce()
    {
        using var client = factory.CreateClient(Personas.Cora);
        var (caseId, plan, _) = await CarePlanApi.OpenAsync(client);
        var call = plan.Milestone(Call);
        var message = new TaskCompleted(Guid.CreateVersion7(), caseId, Guid.CreateVersion7(), DateTimeOffset.UtcNow, MilestoneId: call.Id);
        (await factory.HandleAsync(message)).SentEvents().Count.ShouldBe(1);
        var (first, firstETag) = await CarePlanApi.ReadCurrentAsync(client, caseId);

        // A copy with a new message id (the inbox only catches the same id) and a second task for the same milestone.
        var again = await factory.HandleAsync(message);
        var secondTask = await factory.HandleAsync(message with { TaskId = Guid.CreateVersion7() });

        again.SentEvents().ShouldBeEmpty();
        secondTask.SentEvents().ShouldBeEmpty();
        var (after, afterETag) = await CarePlanApi.ReadCurrentAsync(client, caseId);
        afterETag.ShouldBe(firstETag, "nothing was saved");
        after.Milestone(Call).ShouldBe(first.Milestone(Call));
    }

    [IntegrationFact]
    public async Task AppointmentCompleted_ForAMilestone_CompletesItWithTheAppointment()
    {
        using var client = factory.CreateClient(Personas.Cora);
        var (caseId, plan, _) = await CarePlanApi.OpenAsync(client);
        var cardiology = plan.Milestone(Cardiology);
        var appointmentId = Guid.CreateVersion7();

        var session = await factory.HandleAsync(new AppointmentCompleted(appointmentId, caseId, AppointmentType.Specialist, DateTimeOffset.UtcNow, cardiology.Id));

        var (after, _) = await CarePlanApi.ReadCurrentAsync(client, caseId);
        after.Milestone(Cardiology).CompletedBy.ShouldBe(new MilestoneSourceResponse(MilestoneSourceKind.Appointment, appointmentId));
        var published = session.SentEvents<Published.MilestoneCompleted>().ShouldHaveSingleItem();
        (published.Source, published.AppointmentId, published.TaskId).ShouldBe((Published.MilestoneCompletionSource.Appointment, appointmentId, (Guid?)null));
    }

    [IntegrationFact]
    public async Task TaskCompleted_ForAMilestoneCompletedByACoordinator_ChangesNothing()
    {
        using var client = factory.CreateClient(Personas.Cora);
        var (caseId, plan, etag) = await CarePlanApi.OpenAsync(client);
        var call = plan.Milestone(Call);
        var (_, completedETag) = await CarePlanApi.ShouldBePlanAsync(await CarePlanApi.CompleteAsync(client, caseId, call.Id, etag));

        var session = await factory.HandleAsync(new TaskCompleted(Guid.CreateVersion7(), caseId, Guid.CreateVersion7(), DateTimeOffset.UtcNow, MilestoneId: call.Id));

        session.SentEvents().ShouldBeEmpty();
        var (after, afterETag) = await CarePlanApi.ReadCurrentAsync(client, caseId);
        afterETag.ShouldBe(completedETag);
        after.Milestone(Call).CompletedBy.ShouldBe(new MilestoneSourceResponse(MilestoneSourceKind.Manual, null));
    }

    [IntegrationFact]
    public async Task Events_ThatCannotCompleteAMilestone_AreDropped_WithoutAChange()
    {
        using var client = factory.CreateClient(Personas.Cora);
        var (caseId, plan, etag) = await CarePlanApi.OpenAsync(client);
        var (otherCaseId, _, _) = await CarePlanApi.OpenAsync(client);
        var call = plan.Milestone(Call);

        TaskCompleted[] dropped =
        [
            new(Guid.CreateVersion7(), caseId, Guid.CreateVersion7(), DateTimeOffset.UtcNow),                              // no milestone
            new(Guid.CreateVersion7(), caseId, Guid.CreateVersion7(), DateTimeOffset.UtcNow, MilestoneId: Guid.CreateVersion7()), // unknown
            new(Guid.CreateVersion7(), otherCaseId, Guid.CreateVersion7(), DateTimeOffset.UtcNow, MilestoneId: call.Id),   // another case
        ];
        foreach (var message in dropped)
        {
            (await factory.HandleAsync(message)).SentEvents().ShouldBeEmpty();
        }

        var (after, afterETag) = await CarePlanApi.ReadCurrentAsync(client, caseId);
        afterETag.ShouldBe(etag);
        after.Milestone(Call).Status.ShouldBe(MilestoneStatus.Pending);
    }

    [IntegrationFact]
    public async Task TaskCompleted_ForAMissedMilestone_CompletesItLate_AndPublishesMilestoneCompleted()
    {
        using var client = factory.CreateClient(Personas.Cora);
        var (caseId, plan) = await OpenWithMissedCallAsync(client);
        var missed = plan.Milestone(Call);
        var taskId = Guid.CreateVersion7();

        var session = await factory.HandleAsync(new TaskCompleted(taskId, caseId, Guid.CreateVersion7(), DateTimeOffset.UtcNow, MilestoneId: missed.Id));

        var (after, _) = await CarePlanApi.ReadCurrentAsync(client, caseId);
        var completed = after.Milestone(Call);
        after.ShouldSatisfyAllConditions(
            () => completed.Status.ShouldBe(MilestoneStatus.Completed),
            () => completed.CompletedBy.ShouldBe(new MilestoneSourceResponse(MilestoneSourceKind.Task, taskId)),
            () => completed.BecameDueAt.ShouldBe(missed.BecameDueAt),
            () => completed.ResolvedAt.ShouldNotBeNull().ShouldBeGreaterThanOrEqualTo(missed.ResolvedAt.ShouldNotBeNull()),
            () => after.Status.ShouldBe(CarePlanStatus.Active),
            () => after.Progress.Missed.ShouldBe(plan.Progress.Missed - 1),
            () => session.SentEvents().ShouldHaveSingleItem().ShouldBe(new Published.MilestoneCompleted(
                missed.Id, plan.Id, caseId, Call, Published.MilestoneCompletionSource.Task, completed.ResolvedAt!.Value, TaskId: taskId)));
    }

    [IntegrationFact]
    public async Task AppointmentCompleted_ForAMissedMilestone_CompletesItLate()
    {
        using var client = factory.CreateClient(Personas.Cora);
        var (caseId, plan) = await OpenWithMissedCallAsync(client);
        var appointmentId = Guid.CreateVersion7();

        var session = await factory.HandleAsync(new AppointmentCompleted(appointmentId, caseId, AppointmentType.FollowUp, DateTimeOffset.UtcNow, plan.Milestone(Call).Id));

        var (after, _) = await CarePlanApi.ReadCurrentAsync(client, caseId);
        after.Milestone(Call).CompletedBy.ShouldBe(new MilestoneSourceResponse(MilestoneSourceKind.Appointment, appointmentId));
        session.SentEvents<Published.MilestoneCompleted>().ShouldHaveSingleItem().AppointmentId.ShouldBe(appointmentId);
    }

    [IntegrationFact]
    public async Task TaskCompleted_ForAMissedMilestone_DeliveredTwice_CompletesOnce_AndPublishesOnce()
    {
        using var client = factory.CreateClient(Personas.Cora);
        var (caseId, plan) = await OpenWithMissedCallAsync(client);
        var message = new TaskCompleted(Guid.CreateVersion7(), caseId, Guid.CreateVersion7(), DateTimeOffset.UtcNow, MilestoneId: plan.Milestone(Call).Id);
        (await factory.HandleAsync(message)).SentEvents().Count.ShouldBe(1);
        var (first, firstETag) = await CarePlanApi.ReadCurrentAsync(client, caseId);

        var again = await factory.HandleAsync(message);
        var secondTask = await factory.HandleAsync(message with { TaskId = Guid.CreateVersion7() });

        again.SentEvents().ShouldBeEmpty();
        secondTask.SentEvents().ShouldBeEmpty();
        var (after, afterETag) = await CarePlanApi.ReadCurrentAsync(client, caseId);
        afterETag.ShouldBe(firstETag, "nothing was saved");
        after.Milestone(Call).ShouldBe(first.Milestone(Call));
    }

    [IntegrationFact]
    public async Task TaskCompleted_ForTheMissedMilestoneOfACompletedPlan_CompletesItLate_AndTheCompletedPlanStaysCompleted()
    {
        using var client = factory.CreateClient(Personas.Cora);
        var (caseId, plan, _) = await CarePlanApi.OpenAsync(client, CaseApi.Today.AddDays(-60));
        await RunSchedulerAsync();
        var (missedPlan, _) = await CarePlanApi.ReadCurrentAsync(client, caseId);
        missedPlan.Status.ShouldBe(CarePlanStatus.Completed, "every milestone was missed");
        var taskId = Guid.CreateVersion7();

        var session = await factory.HandleAsync(new TaskCompleted(taskId, caseId, Guid.CreateVersion7(), DateTimeOffset.UtcNow, MilestoneId: plan.Milestone(Call).Id));

        var (after, _) = await CarePlanApi.ReadCurrentAsync(client, caseId);
        after.ShouldSatisfyAllConditions(
            () => after.Milestone(Call).Status.ShouldBe(MilestoneStatus.Completed),
            () => after.Status.ShouldBe(CarePlanStatus.Completed),
            () => after.EndedAt.ShouldBe(missedPlan.EndedAt),
            () => after.Progress.Missed.ShouldBe(missedPlan.Progress.Missed - 1),
            () => session.SentEvents<Published.MilestoneCompleted>().ShouldHaveSingleItem().TaskId.ShouldBe(taskId));
    }

    [IntegrationFact]
    public async Task TaskCompleted_ForASkippedMilestone_ChangesNothing()
    {
        using var client = factory.CreateClient(Personas.Cora);
        var (caseId, plan, etag) = await CarePlanApi.OpenAsync(client);
        using var skipped = await CarePlanApi.SkipAsync(client, caseId, plan.Milestone(Call).Id, etag, new { reason = "Reached at discharge." });
        var (_, skippedETag) = await CarePlanApi.ShouldBePlanAsync(skipped);

        var session = await factory.HandleAsync(new TaskCompleted(Guid.CreateVersion7(), caseId, Guid.CreateVersion7(), DateTimeOffset.UtcNow, MilestoneId: plan.Milestone(Call).Id));

        session.SentEvents().ShouldBeEmpty();
        var (after, afterETag) = await CarePlanApi.ReadCurrentAsync(client, caseId);
        afterETag.ShouldBe(skippedETag);
        after.Milestone(Call).Status.ShouldBe(MilestoneStatus.Skipped);
    }

    [IntegrationFact]
    public async Task TaskCompleted_ForAMissedMilestone_OfAnotherCase_OrOfAClosedCase_ChangesNothing()
    {
        using var client = factory.CreateClient(Personas.Cora);
        var (caseId, plan) = await OpenWithMissedCallAsync(client);
        var (otherCaseId, _, _) = await CarePlanApi.OpenAsync(client);
        var (closedCaseId, closedPlan) = await OpenWithMissedCallAsync(client);
        using var current = await CaseApi.GetCaseAsync(client, closedCaseId);
        current.StatusCode.ShouldBe(HttpStatusCode.OK);
        using var closed = await CaseApi.TransitionAsync(client, closedCaseId, new { action = "close", outcome = "lostToFollowUp" }, current.Headers.ETag);
        closed.StatusCode.ShouldBe(HttpStatusCode.OK);
        var (_, etag) = await CarePlanApi.ReadCurrentAsync(client, caseId);
        var (canceledPlan, canceledETag) = await CarePlanApi.ReadCurrentAsync(client, closedCaseId);
        canceledPlan.Status.ShouldBe(CarePlanStatus.Canceled);

        // The milestone of one case named with another case's id, and the missed milestone of a canceled plan.
        (await factory.HandleAsync(new TaskCompleted(Guid.CreateVersion7(), otherCaseId, Guid.CreateVersion7(), DateTimeOffset.UtcNow, MilestoneId: plan.Milestone(Call).Id)))
            .SentEvents().ShouldBeEmpty();
        (await factory.HandleAsync(new TaskCompleted(Guid.CreateVersion7(), closedCaseId, Guid.CreateVersion7(), DateTimeOffset.UtcNow, MilestoneId: closedPlan.Milestone(Call).Id)))
            .SentEvents().ShouldBeEmpty();

        var (after, afterETag) = await CarePlanApi.ReadCurrentAsync(client, caseId);
        var (closedAfter, closedAfterETag) = await CarePlanApi.ReadCurrentAsync(client, closedCaseId);
        (afterETag, closedAfterETag).ShouldBe((etag, canceledETag));
        after.Milestone(Call).Status.ShouldBe(MilestoneStatus.Missed);
        closedAfter.Milestone(Call).Status.ShouldBe(MilestoneStatus.Missed);
    }

    [IntegrationFact]
    public async Task TaskCompleted_ForAMilestoneOfAClosedCase_ChangesNothing()
    {
        using var client = factory.CreateClient(Personas.Cora);
        var (opened, caseETag) = await CaseApi.OpenAsync(client, CaseApi.NewPatientRef());
        using var closed = await CaseApi.TransitionAsync(client, opened.Id, new { action = "close", outcome = "careTransferred" }, caseETag);
        closed.StatusCode.ShouldBe(HttpStatusCode.OK);
        var (plan, planETag) = await CarePlanApi.ReadCurrentAsync(client, opened.Id);
        plan.Status.ShouldBe(CarePlanStatus.Canceled);

        var session = await factory.HandleAsync(new TaskCompleted(Guid.CreateVersion7(), opened.Id, Guid.CreateVersion7(), DateTimeOffset.UtcNow, MilestoneId: plan.Milestone(Call).Id));

        session.SentEvents().ShouldBeEmpty();
        var (after, afterETag) = await CarePlanApi.ReadCurrentAsync(client, opened.Id);
        afterETag.ShouldBe(planETag);
        after.Milestone(Call).Status.ShouldBe(MilestoneStatus.Pending);
    }

    /// <summary>
    /// Opens a case discharged ten days ago and runs the milestone scheduler now, as the host's scheduler would: the
    /// 48-hour call, due eight days ago, is past its grace period and Missed, and the plan stays active.
    /// </summary>
    private async Task<(Guid CaseId, CarePlanResponse Plan)> OpenWithMissedCallAsync(HttpClient client)
    {
        var (caseId, _, _) = await CarePlanApi.OpenAsync(client, CaseApi.Today.AddDays(-10));
        await RunSchedulerAsync();
        var (plan, _) = await CarePlanApi.ReadCurrentAsync(client, caseId);
        plan.Milestone(Call).Status.ShouldBe(MilestoneStatus.Missed);
        plan.Status.ShouldBe(CarePlanStatus.Active);
        return (caseId, plan);
    }

    /// <summary>Runs the milestone scheduler once at the current time (the host's own scheduler is off in these tests).</summary>
    private async Task RunSchedulerAsync() =>
        _ = await factory.Services.GetRequiredService<MilestoneScheduler>().RunOnceAsync(DateTimeOffset.UtcNow, TestContext.Current.CancellationToken);
}
