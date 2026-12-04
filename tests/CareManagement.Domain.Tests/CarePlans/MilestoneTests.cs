using System.Runtime.CompilerServices;
using CareManagement.Domain.CarePlans;
using CareManagement.Domain.Common;
using CareManagement.Domain.Tests.Support;
using static CareManagement.Domain.Tests.Support.Synthetic;

namespace CareManagement.Domain.Tests.CarePlans;

/// <summary>
/// The milestone state machine, run through <see cref="CarePlan"/>, the plan's automatic completion, and the late
/// completion of a missed milestone by a coordination task (#79).
/// </summary>
public sealed class MilestoneTests
{
    /// <summary>The milestone commands of the plan. <see cref="Complete"/> is a coordinator's; <see cref="CompleteFromTask"/> a task's.</summary>
    public enum MilestoneAction
    {
        MarkDue,
        Complete,
        CompleteFromTask,
        Skip,
        MarkMissed,
    }

    /// <summary>The coordination task of the <see cref="MilestoneAction.CompleteFromTask"/> action.</summary>
    private static readonly MilestoneSource FollowUpTask = MilestoneSource.FromTask(Guid.Parse("0190d000-0000-7000-8000-00000000a079")).ShouldSucceed();

    /// <summary>The milestone state machine, written out independently of the implementation.</summary>
    public static readonly (MilestoneStatus From, MilestoneAction Action, MilestoneStatus To)[] AllowedTransitions =
    [
        (MilestoneStatus.Pending, MilestoneAction.MarkDue, MilestoneStatus.Due),
        (MilestoneStatus.Pending, MilestoneAction.Complete, MilestoneStatus.Completed),
        (MilestoneStatus.Pending, MilestoneAction.CompleteFromTask, MilestoneStatus.Completed),
        (MilestoneStatus.Pending, MilestoneAction.Skip, MilestoneStatus.Skipped),
        (MilestoneStatus.Due, MilestoneAction.Complete, MilestoneStatus.Completed),
        (MilestoneStatus.Due, MilestoneAction.CompleteFromTask, MilestoneStatus.Completed),
        (MilestoneStatus.Due, MilestoneAction.Skip, MilestoneStatus.Skipped),
        (MilestoneStatus.Due, MilestoneAction.MarkMissed, MilestoneStatus.Missed),
        // The late completion (#79): only a coordination task or appointment completes a missed milestone.
        (MilestoneStatus.Missed, MilestoneAction.CompleteFromTask, MilestoneStatus.Completed),
    ];

    public static TheoryData<MilestoneStatus, MilestoneAction, MilestoneStatus> Allowed =>
        [.. AllowedTransitions.Select(transition => (transition.From, transition.Action, transition.To))];

    /// <summary>Every other pair, except completing a completed milestone, which is idempotent rather than refused.</summary>
    public static TheoryData<MilestoneStatus, MilestoneAction> Forbidden =>
    [
        .. from status in Enum.GetValues<MilestoneStatus>()
           from action in Enum.GetValues<MilestoneAction>()
           where !AllowedTransitions.Any(transition => transition.From == status && transition.Action == action)
               && !(status == MilestoneStatus.Completed && IsCompletion(action))
           select (status, action),
    ];

    /// <summary>
    /// Every milestone command on a plan that is not active. Completing a milestone of a completed plan is left out:
    /// all its milestones are completed there (<see cref="PlanIn"/>), and completing a completed one is idempotent. The
    /// late completion of a completed plan's missed milestone has its own tests.
    /// </summary>
    public static TheoryData<CarePlanStatus, MilestoneAction> InactivePlanActions =>
    [
        .. from status in new[] { CarePlanStatus.Draft, CarePlanStatus.Completed, CarePlanStatus.Canceled }
           from action in Enum.GetValues<MilestoneAction>()
           where !(status == CarePlanStatus.Completed && IsCompletion(action))
           select (status, action),
    ];

    public static TheoryData<MilestoneAction> Actions => [.. Enum.GetValues<MilestoneAction>()];

    [Fact]
    public void TransitionMatrix_CoversEveryStatusAndAction()
    {
        // + 2: completing a completed milestone, by a coordinator or by a task, is idempotent (AlreadyCompleted).
        (Allowed.Count + Forbidden.Count + 2).ShouldBe(Enum.GetValues<MilestoneStatus>().Length * Enum.GetValues<MilestoneAction>().Length);
    }

    [Theory]
    [MemberData(nameof(Allowed))]
    public void Transition_Allowed_ChangesStatusAndRaisesOneEvent(MilestoneStatus from, MilestoneAction action, MilestoneStatus to)
    {
        var (plan, milestone) = ActivePlanWithFirstMilestoneIn(from);

        var transition = Execute(plan, milestone.Id, action, AfterAllDueDates);

        plan.ShouldSatisfyAllConditions(
            () => transition.ShouldBe(new Transition<MilestoneStatus>(from, to)),
            () => milestone.Status.ShouldBe(to),
            () => milestone.IsTerminal.ShouldBe(to != MilestoneStatus.Due),
            () => plan.Status.ShouldBe(CarePlanStatus.Active),
            () => plan.DomainEvents.ShouldBe([ExpectedEvent(plan, milestone, action, from, AfterAllDueDates)]));
    }

    [Theory]
    [MemberData(nameof(Forbidden))]
    public void Transition_Forbidden_ReturnsInvalidTransitionAndChangesNothing(MilestoneStatus from, MilestoneAction action)
    {
        var (plan, milestone) = ActivePlanWithFirstMilestoneIn(from);
        var resolvedAt = milestone.ResolvedAt;

        var outcome = ExecuteRaw(plan, milestone.Id, action, AfterAllDueDates);

        var error = outcome.ShouldFailWith<DomainError.InvalidTransition>();
        plan.ShouldSatisfyAllConditions(
            () => error.ShouldBe(new DomainError.InvalidTransition("Milestone", milestone.Id, from.ToString(), MilestoneVerb(action))),
            () => milestone.Status.ShouldBe(from),
            () => milestone.ResolvedAt.ShouldBe(resolvedAt),
            () => plan.Status.ShouldBe(CarePlanStatus.Active),
            () => plan.DomainEvents.ShouldBeEmpty());
    }

    [Theory]
    [MemberData(nameof(InactivePlanActions))]
    public void MilestoneAction_WhenPlanIsNotActive_ReturnsInvalidTransitionForThePlan(CarePlanStatus planStatus, MilestoneAction action)
    {
        var plan = PlanIn(planStatus);
        var milestone = plan.Milestones[^1];
        var statusBefore = milestone.Status;

        var error = ExecuteRaw(plan, milestone.Id, action, AfterAllDueDates).ShouldFailWith<DomainError.InvalidTransition>();

        plan.ShouldSatisfyAllConditions(
            () => error.ShouldBe(new DomainError.InvalidTransition("CarePlan", plan.Id, planStatus.ToString(), PlanVerb(action))),
            () => milestone.Status.ShouldBe(statusBefore),
            () => plan.Status.ShouldBe(planStatus),
            () => plan.DomainEvents.ShouldBeEmpty());
    }

    [Theory]
    [MemberData(nameof(Actions))]
    public void MilestoneAction_ForUnknownMilestone_ReturnsNotFound(MilestoneAction action)
    {
        var plan = PlanIn(CarePlanStatus.Active);
        var unknown = Guid.CreateVersion7(Now);

        var outcome = ExecuteRaw(plan, unknown, action, AfterAllDueDates);

        outcome.ShouldFailWith<DomainError.NotFound>().ShouldBe(new DomainError.NotFound("Milestone", unknown));
        plan.DomainEvents.ShouldBeEmpty();
    }

    [Fact]
    public void MarkDue_BeforeTheDueDate_ReturnsRuleViolatedAndStaysPending()
    {
        var (plan, milestone) = ActivePlanWithFirstMilestoneIn(MilestoneStatus.Pending);
        var dayBefore = new DateTimeOffset(milestone.DueDate.AddDays(-1), new TimeOnly(23, 59), TimeSpan.Zero);

        var error = plan.MarkMilestoneDue(milestone.Id, dayBefore).ShouldFailWith<DomainError.RuleViolated>();

        error.Rule.ShouldBe("milestone.not-yet-due");
        milestone.Status.ShouldBe(MilestoneStatus.Pending);
        plan.DomainEvents.ShouldBeEmpty();
    }

    [Fact]
    public void MarkDue_OnTheDueDate_MarksDueAndRecordsTheTime()
    {
        var (plan, milestone) = ActivePlanWithFirstMilestoneIn(MilestoneStatus.Pending);
        var dueMorning = new DateTimeOffset(milestone.DueDate, new TimeOnly(0, 0), TimeSpan.Zero);

        plan.MarkMilestoneDue(milestone.Id, dueMorning).ShouldSucceed();

        milestone.Status.ShouldBe(MilestoneStatus.Due);
        milestone.BecameDueAt.ShouldBe(dueMorning);
        milestone.ResolvedAt.ShouldBeNull();
    }

    [Fact]
    public void Complete_FromATask_RecordsTheSource()
    {
        var (plan, milestone) = ActivePlanWithFirstMilestoneIn(MilestoneStatus.Due);
        var taskId = Guid.CreateVersion7(Now);
        var source = MilestoneSource.FromTask(taskId).ShouldSucceed();

        var recorded = plan.CompleteMilestone(milestone.Id, source, AfterAllDueDates).ShouldBeCase<CompletionRecorded>();

        recorded.ShouldBe(new CompletionRecorded(milestone.Id, new Transition<MilestoneStatus>(MilestoneStatus.Due, MilestoneStatus.Completed)));
        milestone.CompletedBy.ShouldBe(source);
        milestone.CompletedBy!.ReferenceId.ShouldBe(taskId);
        milestone.ResolvedAt.ShouldBe(AfterAllDueDates);
    }

    [Fact]
    public void Complete_AlreadyCompleted_ReturnsAlreadyCompletedWithTheFirstCompletion_AndRaisesNothing()
    {
        var (plan, milestone) = ActivePlanWithFirstMilestoneIn(MilestoneStatus.Completed);
        var redelivered = MilestoneSource.FromAppointment(Guid.CreateVersion7(Now)).ShouldSucceed();

        var already = plan.CompleteMilestone(milestone.Id, redelivered, AfterAllDueDates).ShouldBeCase<AlreadyCompleted>();

        already.ShouldBe(new AlreadyCompleted(milestone.Id, MilestoneSource.Manual, Now));
        milestone.CompletedBy.ShouldBe(MilestoneSource.Manual);
        plan.DomainEvents.ShouldBeEmpty();
    }

    [Fact]
    public void Complete_AlreadyCompletedInACompletedPlan_ReturnsAlreadyCompleted()
    {
        var plan = PlanIn(CarePlanStatus.Completed);

        plan.CompleteMilestone(plan.Milestones[^1].Id, MilestoneSource.Manual, AfterAllDueDates).ShouldBeCase<AlreadyCompleted>();
        plan.DomainEvents.ShouldBeEmpty();
    }

    [Fact]
    public void Complete_AlreadyCompletedInACanceledPlan_ReturnsAlreadyCompleted()
    {
        var (plan, milestone) = ActivePlanWithFirstMilestoneIn(MilestoneStatus.Completed);
        plan.Cancel(AReason(), Now).ShouldSucceed();

        plan.CompleteMilestone(milestone.Id, MilestoneSource.Manual, AfterAllDueDates).ShouldBeCase<AlreadyCompleted>();
    }

    [Fact]
    public void LateCompletion_FromATask_CompletesTheMissedMilestone_KeepsWhenItBecameDue_AndRecordsTheTask()
    {
        var (plan, milestone) = ActivePlanWithFirstMilestoneIn(MilestoneStatus.Missed);
        var becameDueAt = milestone.BecameDueAt;
        var completedAt = AfterAllDueDates.AddDays(1);

        var recorded = plan.CompleteMilestone(milestone.Id, FollowUpTask, completedAt).ShouldBeCase<CompletionRecorded>();

        plan.ShouldSatisfyAllConditions(
            () => recorded.Transition.ShouldBe(new Transition<MilestoneStatus>(MilestoneStatus.Missed, MilestoneStatus.Completed)),
            () => milestone.Status.ShouldBe(MilestoneStatus.Completed),
            () => milestone.CompletedBy.ShouldBe(FollowUpTask),
            () => milestone.ResolvedAt.ShouldBe(completedAt),
            () => milestone.BecameDueAt.ShouldBe(becameDueAt),
            () => plan.Status.ShouldBe(CarePlanStatus.Active),
            () => plan.DomainEvents.ShouldBe(
            [
                new MilestoneCompleted(plan.Id, plan.CaseId, milestone.Id, milestone.Code, MilestoneStatus.Missed, FollowUpTask, completedAt),
            ]));
    }

    [Fact]
    public void LateCompletion_FromAnAppointment_CompletesTheMissedMilestone()
    {
        var (plan, milestone) = ActivePlanWithFirstMilestoneIn(MilestoneStatus.Missed);
        var appointment = MilestoneSource.FromAppointment(Guid.CreateVersion7(Now)).ShouldSucceed();

        plan.CompleteMilestone(milestone.Id, appointment, AfterAllDueDates).ShouldBeCase<CompletionRecorded>();

        milestone.CompletedBy.ShouldBe(appointment);
    }

    [Fact]
    public void LateCompletion_ByACoordinator_IsRefused()
    {
        var (plan, milestone) = ActivePlanWithFirstMilestoneIn(MilestoneStatus.Missed);

        var error = plan.CompleteMilestone(milestone.Id, MilestoneSource.Manual, AfterAllDueDates).ShouldFailWith<DomainError.InvalidTransition>();

        error.ShouldBe(new DomainError.InvalidTransition("Milestone", milestone.Id, nameof(MilestoneStatus.Missed), "Complete"));
        milestone.Status.ShouldBe(MilestoneStatus.Missed);
        plan.DomainEvents.ShouldBeEmpty();
    }

    [Fact]
    public void LateCompletion_Twice_ReturnsAlreadyCompletedWithTheFirstTask()
    {
        var (plan, milestone) = ActivePlanWithFirstMilestoneIn(MilestoneStatus.Missed);
        plan.CompleteMilestone(milestone.Id, FollowUpTask, AfterAllDueDates).ShouldBeCase<CompletionRecorded>();
        _ = plan.DequeueDomainEvents();
        var secondTask = MilestoneSource.FromTask(Guid.CreateVersion7(Now)).ShouldSucceed();

        var already = plan.CompleteMilestone(milestone.Id, secondTask, AfterAllDueDates.AddHours(1)).ShouldBeCase<AlreadyCompleted>();

        already.ShouldBe(new AlreadyCompleted(milestone.Id, FollowUpTask, AfterAllDueDates));
        plan.DomainEvents.ShouldBeEmpty();
    }

    [Fact]
    public void LateCompletion_OfTheMilestoneWhoseMissCompletedThePlan_KeepsThePlanCompleted()
    {
        var (plan, first) = ActivePlanWithFirstMilestoneIn(MilestoneStatus.Skipped);
        var last = plan.Milestones[1];
        plan.MarkMilestoneDue(last.Id, AfterAllDueDates).ShouldSucceed();
        plan.MarkMilestoneMissed(last.Id, AfterAllDueDates).ShouldSucceed();
        plan.Status.ShouldBe(CarePlanStatus.Completed);
        _ = plan.DequeueDomainEvents();
        var completedAt = AfterAllDueDates.AddDays(2);

        plan.CompleteMilestone(last.Id, FollowUpTask, completedAt).ShouldBeCase<CompletionRecorded>();

        plan.ShouldSatisfyAllConditions(
            () => last.Status.ShouldBe(MilestoneStatus.Completed),
            () => first.Status.ShouldBe(MilestoneStatus.Skipped),
            () => plan.Status.ShouldBe(CarePlanStatus.Completed),
            () => plan.EndedAt.ShouldBe(AfterAllDueDates, "the plan ended when its last milestone was resolved"),
            () => plan.DomainEvents.ShouldBe(
            [
                new MilestoneCompleted(plan.Id, plan.CaseId, last.Id, last.Code, MilestoneStatus.Missed, FollowUpTask, completedAt),
            ]));
    }

    [Fact]
    public void LateCompletion_ByACoordinator_InACompletedPlan_ReturnsInvalidTransitionForThePlan()
    {
        var plan = PlanWithEveryMilestoneMissed();

        var error = plan.CompleteMilestone(plan.Milestones[0].Id, MilestoneSource.Manual, AfterAllDueDates).ShouldFailWith<DomainError.InvalidTransition>();

        error.ShouldBe(new DomainError.InvalidTransition("CarePlan", plan.Id, nameof(CarePlanStatus.Completed), nameof(CarePlan.CompleteMilestone)));
        plan.Milestones.ShouldAllBe(milestone => milestone.Status == MilestoneStatus.Missed);
    }

    [Fact]
    public void LateCompletion_InACanceledPlan_ReturnsInvalidTransitionForThePlan()
    {
        var (plan, milestone) = ActivePlanWithFirstMilestoneIn(MilestoneStatus.Missed);
        plan.Cancel(AReason(), AfterAllDueDates).ShouldSucceed();
        _ = plan.DequeueDomainEvents();

        var error = plan.CompleteMilestone(milestone.Id, FollowUpTask, AfterAllDueDates).ShouldFailWith<DomainError.InvalidTransition>();

        error.ShouldBe(new DomainError.InvalidTransition("CarePlan", plan.Id, nameof(CarePlanStatus.Canceled), nameof(CarePlan.CompleteMilestone)));
        milestone.Status.ShouldBe(MilestoneStatus.Missed);
        plan.DomainEvents.ShouldBeEmpty();
    }

    [Fact]
    public void LateCompletion_OfASkippedMilestone_IsRefused()
    {
        var (plan, milestone) = ActivePlanWithFirstMilestoneIn(MilestoneStatus.Skipped);

        var error = plan.CompleteMilestone(milestone.Id, FollowUpTask, AfterAllDueDates).ShouldFailWith<DomainError.InvalidTransition>();

        error.ShouldBe(new DomainError.InvalidTransition("Milestone", milestone.Id, nameof(MilestoneStatus.Skipped), "Complete"));
        milestone.Status.ShouldBe(MilestoneStatus.Skipped);
    }

    [Fact]
    public void Skip_RecordsTheReason()
    {
        var (plan, milestone) = ActivePlanWithFirstMilestoneIn(MilestoneStatus.Pending);
        var reason = AReason("Patient already has a cardiology appointment.");

        plan.SkipMilestone(milestone.Id, reason, Now).ShouldSucceed();

        milestone.SkipReason.ShouldBe(reason);
        milestone.ResolvedAt.ShouldBe(Now);
    }

    [Theory]
    [InlineData(MilestoneAction.Complete)]
    [InlineData(MilestoneAction.Skip)]
    [InlineData(MilestoneAction.MarkMissed)]
    public void ResolvingTheLastOpenMilestone_CompletesThePlan(MilestoneAction lastAction)
    {
        var (plan, first) = ActivePlanWithFirstMilestoneIn(MilestoneStatus.Skipped);
        var last = plan.Milestones[1];
        plan.MarkMilestoneDue(last.Id, AfterAllDueDates).ShouldSucceed();
        _ = plan.DequeueDomainEvents();

        Execute(plan, last.Id, lastAction, AfterAllDueDates);

        plan.ShouldSatisfyAllConditions(
            () => first.IsTerminal.ShouldBeTrue(),
            () => plan.Status.ShouldBe(CarePlanStatus.Completed),
            () => plan.EndedAt.ShouldBe(AfterAllDueDates),
            () => plan.IsTerminal.ShouldBeTrue(),
            () => plan.DomainEvents.Count.ShouldBe(2),
            () => plan.DomainEvents[^1].ShouldBe(new CarePlanCompleted(plan.Id, plan.CaseId, AfterAllDueDates)));
    }

    [Fact]
    public void ResolvingAMilestone_WhileAnotherIsOpen_KeepsThePlanActive()
    {
        var (plan, _) = ActivePlanWithFirstMilestoneIn(MilestoneStatus.Completed);

        plan.Status.ShouldBe(CarePlanStatus.Active);
        plan.Milestones[1].IsTerminal.ShouldBeFalse();
    }

    [Fact]
    public void MarkingTheLastMilestoneDue_DoesNotCompleteThePlan()
    {
        var plan = DraftPlan(milestones: 1);
        plan.Activate(Now).ShouldSucceed();

        plan.MarkMilestoneDue(plan.Milestones[0].Id, AfterAllDueDates).ShouldSucceed();

        plan.Status.ShouldBe(CarePlanStatus.Active);
    }

    private static bool IsCompletion(MilestoneAction action) => action is MilestoneAction.Complete or MilestoneAction.CompleteFromTask;

    /// <summary>An active plan with two milestones, both missed, so the plan is Completed.</summary>
    private static CarePlan PlanWithEveryMilestoneMissed()
    {
        var plan = PlanIn(CarePlanStatus.Active);
        foreach (var milestone in plan.Milestones)
        {
            plan.MarkMilestoneDue(milestone.Id, AfterAllDueDates).ShouldSucceed();
            plan.MarkMilestoneMissed(milestone.Id, AfterAllDueDates).ShouldSucceed();
        }

        plan.Status.ShouldBe(CarePlanStatus.Completed);
        _ = plan.DequeueDomainEvents();
        return plan;
    }

    /// <summary>Runs a milestone command and returns the milestone's transition, asserting success.</summary>
    private static Transition<MilestoneStatus> Execute(CarePlan plan, Guid milestoneId, MilestoneAction action, DateTimeOffset now) =>
        action switch
        {
            MilestoneAction.MarkDue => plan.MarkMilestoneDue(milestoneId, now).ShouldSucceed(),
            MilestoneAction.Complete => plan.CompleteMilestone(milestoneId, MilestoneSource.Manual, now).ShouldBeCase<CompletionRecorded>().Transition,
            MilestoneAction.CompleteFromTask => plan.CompleteMilestone(milestoneId, FollowUpTask, now).ShouldBeCase<CompletionRecorded>().Transition,
            MilestoneAction.Skip => plan.SkipMilestone(milestoneId, AReason(), now).ShouldSucceed(),
            MilestoneAction.MarkMissed => plan.MarkMilestoneMissed(milestoneId, now).ShouldSucceed(),
            _ => throw new ArgumentOutOfRangeException(nameof(action), action, null),
        };

    /// <summary>Runs a milestone command with synthetic arguments and returns its union outcome.</summary>
    internal static IUnion ExecuteRaw(CarePlan plan, Guid milestoneId, MilestoneAction action, DateTimeOffset now) => action switch
    {
        MilestoneAction.MarkDue => plan.MarkMilestoneDue(milestoneId, now),
        MilestoneAction.Complete => plan.CompleteMilestone(milestoneId, MilestoneSource.Manual, now),
        MilestoneAction.CompleteFromTask => plan.CompleteMilestone(milestoneId, FollowUpTask, now),
        MilestoneAction.Skip => plan.SkipMilestone(milestoneId, AReason(), now),
        MilestoneAction.MarkMissed => plan.MarkMilestoneMissed(milestoneId, now),
        _ => throw new ArgumentOutOfRangeException(nameof(action), action, null),
    };

    private static IDomainEvent ExpectedEvent(CarePlan plan, Milestone milestone, MilestoneAction action, MilestoneStatus from, DateTimeOffset now) =>
        action switch
        {
            MilestoneAction.MarkDue => new MilestoneBecameDue(plan.Id, plan.CaseId, milestone.Id, milestone.Code, milestone.DueDate, now),
            MilestoneAction.Complete => new MilestoneCompleted(plan.Id, plan.CaseId, milestone.Id, milestone.Code, from, MilestoneSource.Manual, now),
            MilestoneAction.CompleteFromTask => new MilestoneCompleted(plan.Id, plan.CaseId, milestone.Id, milestone.Code, from, FollowUpTask, now),
            MilestoneAction.Skip => new MilestoneSkipped(plan.Id, plan.CaseId, milestone.Id, milestone.Code, from, now),
            MilestoneAction.MarkMissed => new MilestoneMissed(plan.Id, plan.CaseId, milestone.Id, milestone.Code, milestone.DueDate, now),
            _ => throw new ArgumentOutOfRangeException(nameof(action), action, null),
        };

    /// <summary>The action name the milestone reports in <see cref="DomainError.InvalidTransition"/>.</summary>
    private static string MilestoneVerb(MilestoneAction action) => IsCompletion(action) ? nameof(MilestoneAction.Complete) : action.ToString();

    /// <summary>The action name the plan reports in <see cref="DomainError.InvalidTransition"/>: the plan method's name.</summary>
    private static string PlanVerb(MilestoneAction action) => action switch
    {
        MilestoneAction.MarkDue => nameof(CarePlan.MarkMilestoneDue),
        MilestoneAction.Complete or MilestoneAction.CompleteFromTask => nameof(CarePlan.CompleteMilestone),
        MilestoneAction.Skip => nameof(CarePlan.SkipMilestone),
        MilestoneAction.MarkMissed => nameof(CarePlan.MarkMilestoneMissed),
        _ => throw new ArgumentOutOfRangeException(nameof(action), action, null),
    };
}
