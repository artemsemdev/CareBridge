using CareManagement.Domain.CarePlans;
using CareManagement.Domain.Common;
using CareManagement.Domain.Tests.Support;
using static CareManagement.Domain.Tests.Support.Synthetic;

namespace CareManagement.Domain.Tests.CarePlans;

public sealed class CarePlanTests
{
    /// <summary>The plan's own commands. Completion is automatic and covered in <see cref="MilestoneTests"/>.</summary>
    public enum PlanAction
    {
        Activate,
        Cancel,
    }

    /// <summary>The care plan state machine, written out independently of the implementation.</summary>
    public static readonly (CarePlanStatus From, PlanAction Action, CarePlanStatus To)[] AllowedTransitions =
    [
        (CarePlanStatus.Draft, PlanAction.Activate, CarePlanStatus.Active),
        (CarePlanStatus.Draft, PlanAction.Cancel, CarePlanStatus.Canceled),
        (CarePlanStatus.Active, PlanAction.Cancel, CarePlanStatus.Canceled),
    ];

    public static TheoryData<CarePlanStatus, PlanAction, CarePlanStatus> Allowed =>
        [.. AllowedTransitions.Select(transition => (transition.From, transition.Action, transition.To))];

    public static TheoryData<CarePlanStatus, PlanAction> Forbidden =>
    [
        .. from status in Enum.GetValues<CarePlanStatus>()
           from action in Enum.GetValues<PlanAction>()
           where !AllowedTransitions.Any(transition => transition.From == status && transition.Action == action)
           select (status, action),
    ];

    [Fact]
    public void TransitionMatrix_CoversEveryStatusAndAction()
    {
        (Allowed.Count + Forbidden.Count).ShouldBe(Enum.GetValues<CarePlanStatus>().Length * Enum.GetValues<PlanAction>().Length);
    }

    [Fact]
    public void CreateDraft_WithMilestones_CreatesDraftWithPendingMilestonesInTemplateOrder()
    {
        var caseId = Guid.CreateVersion7(Now);
        var definitions = Milestones(3);

        var plan = CarePlan.CreateDraft(caseId, Template, definitions, Now).ShouldSucceed();

        plan.ShouldSatisfyAllConditions(
            () => plan.Id.ShouldNotBe(Guid.Empty),
            () => plan.CaseId.ShouldBe(caseId),
            () => plan.Template.ShouldBe(Template),
            () => plan.Status.ShouldBe(CarePlanStatus.Draft),
            () => plan.CreatedAt.ShouldBe(Now),
            () => plan.ActivatedAt.ShouldBeNull(),
            () => plan.EndedAt.ShouldBeNull(),
            () => plan.Milestones.Select(milestone => milestone.Code).ShouldBe(definitions.Select(definition => definition.Code)),
            () => plan.Milestones.Select(milestone => milestone.DueDate).ShouldBe(definitions.Select(definition => definition.DueDate)),
            () => plan.Milestones.ShouldAllBe(milestone => milestone.Status == MilestoneStatus.Pending),
            () => plan.Milestones.Select(milestone => milestone.Id).Distinct().Count().ShouldBe(3),
            () => plan.DomainEvents.ShouldBe([new CarePlanDrafted(plan.Id, caseId, "heart-failure", 1, Now)]));
    }

    [Fact]
    public void CreateDraft_WithoutMilestones_CreatesEmptyDraft()
    {
        var plan = CarePlan.CreateDraft(Guid.CreateVersion7(Now), Template, [], Now).ShouldSucceed();

        plan.Milestones.ShouldBeEmpty();
    }

    [Fact]
    public void CreateDraft_WithEmptyCaseId_ReturnsValidationFailed()
    {
        CarePlan.CreateDraft(Guid.Empty, Template, Milestones(1), Now)
            .ShouldFailWith<DomainError.ValidationFailed>().Field.ShouldBe("caseId");
    }

    [Fact]
    public void CreateDraft_WithTooManyMilestones_ReturnsValidationFailed()
    {
        CarePlan.CreateDraft(Guid.CreateVersion7(Now), Template, Milestones(CarePlan.MaxMilestones + 1), Now)
            .ShouldFailWith<DomainError.ValidationFailed>().Field.ShouldBe("milestones");
    }

    [Theory]
    [MemberData(nameof(Allowed))]
    public void Transition_Allowed_ChangesStatusAndRaisesOneEvent(CarePlanStatus from, PlanAction action, CarePlanStatus to)
    {
        var plan = PlanIn(from);
        var later = Now.AddHours(1);

        var transition = Execute(plan, action, later).ShouldSucceed();

        IDomainEvent expected = to == CarePlanStatus.Active
            ? new CarePlanActivated(plan.Id, plan.CaseId, later)
            : new CarePlanCanceled(plan.Id, plan.CaseId, from, later);
        plan.ShouldSatisfyAllConditions(
            () => transition.ShouldBe(new Transition<CarePlanStatus>(from, to)),
            () => plan.Status.ShouldBe(to),
            () => plan.DomainEvents.ShouldBe([expected]));
    }

    [Theory]
    [MemberData(nameof(Forbidden))]
    public void Transition_Forbidden_ReturnsInvalidTransitionAndChangesNothing(CarePlanStatus from, PlanAction action)
    {
        var plan = PlanIn(from);

        var error = Execute(plan, action, Now.AddHours(1)).ShouldFailWith<DomainError.InvalidTransition>();

        plan.ShouldSatisfyAllConditions(
            () => error.ShouldBe(new DomainError.InvalidTransition("CarePlan", plan.Id, from.ToString(), action.ToString())),
            () => plan.Status.ShouldBe(from),
            () => plan.DomainEvents.ShouldBeEmpty());
    }

    [Fact]
    public void Activate_WithoutMilestones_ReturnsRuleViolatedAndStaysDraft()
    {
        var plan = DraftPlan(milestones: 0);
        _ = plan.DequeueDomainEvents();

        var error = plan.Activate(Now).ShouldFailWith<DomainError.RuleViolated>();

        error.Rule.ShouldBe("care-plan.has-no-milestones");
        plan.Status.ShouldBe(CarePlanStatus.Draft);
        plan.DomainEvents.ShouldBeEmpty();
    }

    [Fact]
    public void Activate_RecordsActivationTime()
    {
        var plan = DraftPlan();
        var later = Now.AddMinutes(5);

        plan.Activate(later).ShouldSucceed();

        plan.ActivatedAt.ShouldBe(later);
        plan.EndedAt.ShouldBeNull();
    }

    [Fact]
    public void Cancel_RecordsReasonAndEndTime_AndLeavesMilestonesAsTheyAre()
    {
        var (plan, due) = ActivePlanWithFirstMilestoneIn(MilestoneStatus.Due);
        var reason = AReason("Coordinator replaced the plan.");
        var later = Now.AddDays(3);

        plan.Cancel(reason, later).ShouldSucceed();

        plan.ShouldSatisfyAllConditions(
            () => plan.CancellationReason.ShouldBe(reason),
            () => plan.EndedAt.ShouldBe(later),
            () => plan.IsTerminal.ShouldBeTrue(),
            () => due.Status.ShouldBe(MilestoneStatus.Due),
            () => plan.Milestones[1].Status.ShouldBe(MilestoneStatus.Pending));
    }

    private static Result<Transition<CarePlanStatus>> Execute(CarePlan plan, PlanAction action, DateTimeOffset now) => action switch
    {
        PlanAction.Activate => plan.Activate(now),
        PlanAction.Cancel => plan.Cancel(AReason(), now),
        _ => throw new ArgumentOutOfRangeException(nameof(action), action, null),
    };
}
