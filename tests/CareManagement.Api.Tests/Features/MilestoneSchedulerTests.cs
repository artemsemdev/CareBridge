using CareBridge.BuildingBlocks.Testing.Auth;
using CareBridge.BuildingBlocks.Testing.Categories;
using CareBridge.BuildingBlocks.Testing.Time;
using CareBridge.BuildingBlocks.Testing.Waiting;
using CareManagement.Api.Features.AdvanceMilestones;
using CareManagement.Api.Tests.Infrastructure;
using CareManagement.Domain.CarePlans;
using CareManagement.Domain.Cases;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;

namespace CareManagement.Api.Tests.Features;

/// <summary>
/// The milestone scheduler against the real database, driven by explicit instants and a <c>FakeTimeProvider</c>: Pending
/// to Due on the due date (UTC), Due to Missed after the grace period, terminal milestones left alone, the plan completing
/// when its last milestone is missed, and a plan that changed concurrently skipped. The host's own scheduler is switched
/// off (<see cref="CareManagementApiFactory"/>). The database is shared, so the runs also move other tests' plans; the
/// tests only look at their own.
/// </summary>
[Collection(CareManagementApiTestGroup.Name)]
public sealed class MilestoneSchedulerTests(CareManagementApiFactory factory)
{
    private const string Call = "follow-up-call-48h";
    private const string Reconciliation = "medication-reconciliation";

    private static CancellationToken CancellationToken => TestContext.Current.CancellationToken;

    private MilestoneScheduler Scheduler => factory.Services.GetRequiredService<MilestoneScheduler>();

    private int GracePeriodDays => factory.Services.GetRequiredService<IOptions<MilestoneSchedulerOptions>>().Value.GracePeriodDays;

    [IntegrationFact]
    public async Task Run_OnTheDueDateInUtc_MarksThePendingMilestoneDue()
    {
        using var client = factory.CreateClient(Personas.Cora);
        var discharged = CaseApi.Today.AddDays(-1);
        var (caseId, _, etag) = await CarePlanApi.OpenAsync(client, discharged);
        var dueDate = discharged.AddDays(2);

        _ = await Scheduler.RunOnceAsync(At(dueDate.AddDays(-1), 23, 59), CancellationToken);
        var (before, beforeETag) = await CarePlanApi.ReadCurrentAsync(client, caseId);
        before.Milestone(Call).Status.ShouldBe(MilestoneStatus.Pending, "one minute before midnight UTC it is not due yet");
        beforeETag.ShouldBe(etag, "a run that moves nothing saves nothing");

        var midnight = At(dueDate, 0, 0);
        _ = await Scheduler.RunOnceAsync(midnight, CancellationToken);

        var (after, afterETag) = await CarePlanApi.ReadCurrentAsync(client, caseId);
        var call = after.Milestone(Call);
        call.Status.ShouldBe(MilestoneStatus.Due);
        call.BecameDueAt.ShouldBe(midnight);
        after.Statuses().Where(status => status.Key != Call).ShouldAllBe(status => status.Value == MilestoneStatus.Pending);
        after.Progress.Due.ShouldBe(1);
        afterETag.ShouldNotBe(etag, "the scheduler's change is a new version of the plan");
    }

    [IntegrationFact]
    public async Task Run_AfterTheGracePeriod_MarksTheDueMilestoneMissed()
    {
        using var client = factory.CreateClient(Personas.Cora);
        var discharged = CaseApi.Today.AddDays(-1);
        var (caseId, _, _) = await CarePlanApi.OpenAsync(client, discharged);
        var dueDate = discharged.AddDays(2);
        _ = await Scheduler.RunOnceAsync(At(dueDate, 1), CancellationToken);

        _ = await Scheduler.RunOnceAsync(At(dueDate.AddDays(GracePeriodDays), 23, 59), CancellationToken);
        (await CarePlanApi.ReadCurrentAsync(client, caseId)).Plan.Milestone(Call).Status
            .ShouldBe(MilestoneStatus.Due, "the last day of the grace period still counts");

        var lastChance = At(dueDate.AddDays(GracePeriodDays + 1), 0, 0);
        _ = await Scheduler.RunOnceAsync(lastChance, CancellationToken);

        var (plan, _) = await CarePlanApi.ReadCurrentAsync(client, caseId);
        var call = plan.Milestone(Call);
        call.Status.ShouldBe(MilestoneStatus.Missed);
        call.ResolvedAt.ShouldBe(lastChance);
        plan.Status.ShouldBe(CarePlanStatus.Active);
    }

    [IntegrationFact]
    public async Task Run_LongAfterTheDueDates_LeavesTerminalMilestonesAndMovesTheRestByTheRule()
    {
        using var client = factory.CreateClient(Personas.Cora);
        var discharged = CaseApi.Today.AddDays(-1);
        var (caseId, plan, etag) = await CarePlanApi.OpenAsync(client, discharged);
        using var completed = await CarePlanApi.CompleteAsync(client, caseId, plan.Milestone(Call).Id, etag);
        var (afterCompletion, completedETag) = await CarePlanApi.ShouldBePlanAsync(completed);
        using var skipped = await CarePlanApi.SkipAsync(client, caseId, plan.Milestone(Reconciliation).Id, completedETag, new { reason = "Done at discharge." });
        var (resolved, _) = await CarePlanApi.ShouldBePlanAsync(skipped);

        var now = At(discharged.AddDays(9), 12);
        _ = await Scheduler.RunOnceAsync(now, CancellationToken);

        var (after, _) = await CarePlanApi.ReadCurrentAsync(client, caseId);
        after.Milestone(Call).ShouldBe(afterCompletion.Milestone(Call), "a completed milestone is never touched");
        after.Milestone(Reconciliation).ShouldBe(resolved.Milestone(Reconciliation), "a skipped milestone is never touched");
        var today = DateOnly.FromDateTime(now.UtcDateTime);
        foreach (var milestone in after.Milestones.Where(milestone => milestone.Code is not (Call or Reconciliation)))
        {
            // Reached late, a pending milestone past its grace period becomes due and is missed in the same run.
            var expected = milestone.DueDate > today ? MilestoneStatus.Pending
                : milestone.DueDate < today.AddDays(-GracePeriodDays) ? MilestoneStatus.Missed
                : MilestoneStatus.Due;
            milestone.Status.ShouldBe(expected, milestone.Code);
        }

        after.Milestone("daily-weight-monitoring").Status.ShouldBe(MilestoneStatus.Missed);
        after.Milestone("thirty-day-review").Status.ShouldBe(MilestoneStatus.Pending);
        after.Status.ShouldBe(CarePlanStatus.Active);
    }

    [IntegrationFact]
    public async Task Run_WhenTheLastOpenMilestoneIsMissed_CompletesThePlan()
    {
        using var client = factory.CreateClient(Personas.Cora);
        var discharged = CaseApi.Today.AddDays(-1);
        var (caseId, plan, _) = await CarePlanApi.OpenAsync(client, discharged);
        var lastDueDate = plan.Milestones.Max(milestone => milestone.DueDate);

        var now = At(lastDueDate.AddDays(GracePeriodDays + 1), 6);
        _ = await Scheduler.RunOnceAsync(now, CancellationToken);

        var (after, _) = await CarePlanApi.ReadCurrentAsync(client, caseId);
        after.Statuses().Values.ShouldAllBe(status => status == MilestoneStatus.Missed);
        after.Status.ShouldBe(CarePlanStatus.Completed);
        after.EndedAt.ShouldBe(now);
        after.Progress.ShouldBe(new(Total: 6, Pending: 0, Due: 0, Completed: 0, Skipped: 0, Missed: 6));
        (await CaseApi.ReadCaseAsync(await CaseApi.GetCaseAsync(client, caseId))).Status
            .ShouldBe(CaseStatus.Active, "a completed plan does not close its case; a coordinator does");
    }

    [IntegrationFact]
    public async Task Run_PlanChangedAfterTheQuery_IsSkippedAndAdvancedByTheNextRun()
    {
        using var client = factory.CreateClient(Personas.Cora);
        var discharged = CaseApi.Today.AddDays(-1);
        var (caseId, plan, etag) = await CarePlanApi.OpenAsync(client, discharged);
        var now = At(discharged.AddDays(2), 8);
        var due = await FindDueAsync(plan.Id, now);
        due.MilestoneIds.ShouldBe([plan.Milestone(Call).Id]);

        // A coordinator (or another replica) changes the plan between the query and the save.
        using var completed = await CarePlanApi.CompleteAsync(client, caseId, plan.Milestone(Reconciliation).Id, etag);
        var (_, coordinatorETag) = await CarePlanApi.ShouldBePlanAsync(completed);

        AdvanceCarePlanResult result;
        await using (var scope = factory.Services.CreateAsyncScope())
        {
            result = await scope.ServiceProvider.GetRequiredService<AdvanceCarePlanHandler>()
                .HandleAsync(due, now, GracePeriodDays, CancellationToken);
        }

        result.ShouldBe(AdvanceCarePlanResult.Skipped);
        var (untouched, untouchedETag) = await CarePlanApi.ReadCurrentAsync(client, caseId);
        untouchedETag.ShouldBe(coordinatorETag, "the scheduler saved nothing over the coordinator's change");
        untouched.Milestone(Call).Status.ShouldBe(MilestoneStatus.Pending);
        untouched.Milestone(Reconciliation).Status.ShouldBe(MilestoneStatus.Completed);

        _ = await Scheduler.RunOnceAsync(now, CancellationToken);

        var (after, _) = await CarePlanApi.ReadCurrentAsync(client, caseId);
        after.Milestone(Call).Status.ShouldBe(MilestoneStatus.Due);
        after.Milestone(Reconciliation).Status.ShouldBe(MilestoneStatus.Completed);
    }

    [IntegrationFact]
    public async Task HostedService_RunsOnStartAndOnEveryTickOfItsClock()
    {
        using var client = factory.CreateClient(Personas.Cora);
        var discharged = CaseApi.Today.AddDays(-1);
        var (caseId, _, _) = await CarePlanApi.OpenAsync(client, discharged);
        var clock = TestClock.Create(At(discharged.AddDays(1), 12));
        var settings = new MilestoneSchedulerOptions { Interval = TimeSpan.FromMinutes(15) };
        using var service = new MilestoneSchedulerService(
            Scheduler, Options.Create(settings), clock, NullLogger<MilestoneSchedulerService>.Instance);

        await service.StartAsync(CancellationToken);
        try
        {
            // The run at start finds nothing of this plan due yet; then the clock reaches the due date and the timer fires.
            clock.AdvanceTo(At(discharged.AddDays(2), 0, 10));

            await Eventually.UntilAsync(
                async _ => (await CarePlanApi.ReadCurrentAsync(client, caseId)).Plan.Milestone(Call).Status == MilestoneStatus.Due,
                TimeSpan.FromSeconds(30),
                "the next tick marks the call due",
                cancellationToken: CancellationToken);
        }
        finally
        {
            await service.StopAsync(CancellationToken);
        }
    }

    [IntegrationFact]
    public async Task HostedService_Disabled_DoesNotRun()
    {
        using var client = factory.CreateClient(Personas.Cora);
        var discharged = CaseApi.Today.AddDays(-1);
        var (caseId, _, etag) = await CarePlanApi.OpenAsync(client, discharged);
        var clock = TestClock.Create(At(discharged.AddDays(40), 12));
        using var service = new MilestoneSchedulerService(
            Scheduler, Options.Create(new MilestoneSchedulerOptions { Enabled = false }), clock, NullLogger<MilestoneSchedulerService>.Instance);

        await service.StartAsync(CancellationToken);
        await (service.ExecuteTask ?? Task.CompletedTask);
        await service.StopAsync(CancellationToken);

        (await CarePlanApi.ReadCurrentAsync(client, caseId)).ETag.ShouldBe(etag);
    }

    [Fact]
    public void Options_OutOfRange_AreInvalid()
    {
        new MilestoneSchedulerOptions().IsValid().ShouldBeTrue("the defaults are valid");
        new MilestoneSchedulerOptions { Interval = TimeSpan.Zero }.IsValid().ShouldBeFalse();
        new MilestoneSchedulerOptions { Interval = TimeSpan.FromDays(2) }.IsValid().ShouldBeFalse();
        new MilestoneSchedulerOptions { GracePeriodDays = -1 }.IsValid().ShouldBeFalse();
        new MilestoneSchedulerOptions { GracePeriodDays = 31 }.IsValid().ShouldBeFalse();
        new MilestoneSchedulerOptions { BatchSize = 0 }.IsValid().ShouldBeFalse();
    }

    [Fact]
    public void Today_IsTheUtcCalendarDate()
    {
        // 23:30 on 30 November in New York is already 1 December in UTC.
        var newYorkEvening = new DateTimeOffset(2026, 11, 30, 23, 30, 0, TimeSpan.FromHours(-5));

        MilestoneSchedule.Today(newYorkEvening).ShouldBe(new DateOnly(2026, 12, 1));
    }

    private static DateTimeOffset At(DateOnly date, int hour, int minute = 0) =>
        new(date.ToDateTime(new TimeOnly(hour, minute)), TimeSpan.Zero);

    private async Task<DueCarePlan> FindDueAsync(Guid planId, DateTimeOffset now)
    {
        await using var scope = factory.Services.CreateAsyncScope();
        var due = await scope.ServiceProvider.GetRequiredService<DueMilestonesQuery>()
            .FindAsync(MilestoneSchedule.Today(now), GracePeriodDays, batchSize: 10_000, exclude: [], CancellationToken);
        return due.Single(plan => plan.CarePlanId == planId);
    }
}
