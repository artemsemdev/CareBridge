using System.Net;
using CareBridge.BuildingBlocks.Testing.Auth;
using CareBridge.BuildingBlocks.Testing.Categories;
using CareManagement.Api.Features.Shared;
using CareManagement.Api.Tests.Infrastructure;
using CareManagement.Domain.CarePlans;
using Coordination.Contracts;
using Published = CareManagement.Contracts;

namespace CareManagement.Api.Tests.Features;

/// <summary>
/// The Wolverine handlers for coordination's <see cref="TaskCompleted"/> and <see cref="AppointmentCompleted"/> (#65),
/// invoked in the API host as if the events had arrived: the milestone is completed with the task or appointment as its
/// source and <c>milestone-completed</c> is published; a second completion, an event without a milestone, an unknown
/// milestone, another case's milestone and a canceled plan change and publish nothing, and none of them fails (no
/// poison loop). CareManagement.Integration.Tests delivers the events through the Service Bus emulator and the inbox.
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
}
