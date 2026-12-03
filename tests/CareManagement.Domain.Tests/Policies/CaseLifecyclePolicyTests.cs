using CareManagement.Domain.CarePlans;
using CareManagement.Domain.Cases;
using CareManagement.Domain.Common;
using CareManagement.Domain.Policies;
using CareManagement.Domain.Tests.Support;
using static CareManagement.Domain.Tests.Support.Synthetic;

namespace CareManagement.Domain.Tests.Policies;

public sealed class CaseLifecyclePolicyTests
{
    [Fact]
    public void ActivateCarePlan_OpenCaseAndDraftPlan_ActivatesBoth()
    {
        var (@case, plan) = CaseWithPlan(CaseStatus.Open, CarePlanStatus.Draft);

        var transition = CaseLifecyclePolicy.ActivateCarePlan(@case, plan, Now).ShouldSucceed();

        @case.ShouldSatisfyAllConditions(
            () => transition.ShouldBe(new Transition<CarePlanStatus>(CarePlanStatus.Draft, CarePlanStatus.Active)),
            () => plan.Status.ShouldBe(CarePlanStatus.Active),
            () => @case.Status.ShouldBe(CaseStatus.Active),
            () => plan.DomainEvents.ShouldBe([new CarePlanActivated(plan.Id, @case.Id, Now)]),
            () => @case.DomainEvents.ShouldBe([new CaseStatusChanged(@case.Id, CaseStatus.Open, CaseStatus.Active, null, Now)]));
    }

    [Theory]
    [InlineData(CaseStatus.Active)]
    [InlineData(CaseStatus.OnHold)]
    [InlineData(CaseStatus.Closed)]
    [InlineData(CaseStatus.Readmitted)]
    public void ActivateCarePlan_CaseNotOpen_ReturnsInvalidTransitionAndChangesNeither(CaseStatus caseStatus)
    {
        var (@case, plan) = CaseWithPlan(caseStatus, CarePlanStatus.Draft);

        var error = CaseLifecyclePolicy.ActivateCarePlan(@case, plan, Now).ShouldFailWith<DomainError.InvalidTransition>();

        AssertUnchanged(error, "Case", @case, caseStatus, plan, CarePlanStatus.Draft);
    }

    [Theory]
    [InlineData(CarePlanStatus.Active)]
    [InlineData(CarePlanStatus.Completed)]
    [InlineData(CarePlanStatus.Canceled)]
    public void ActivateCarePlan_PlanNotDraft_ReturnsInvalidTransitionAndChangesNeither(CarePlanStatus planStatus)
    {
        var (@case, plan) = CaseWithPlan(CaseStatus.Open, planStatus);

        var error = CaseLifecyclePolicy.ActivateCarePlan(@case, plan, Now).ShouldFailWith<DomainError.InvalidTransition>();

        AssertUnchanged(error, "CarePlan", @case, CaseStatus.Open, plan, planStatus);
    }

    [Fact]
    public void ActivateCarePlan_PlanWithoutMilestones_ReturnsRuleViolatedAndChangesNeither()
    {
        var @case = CaseIn(CaseStatus.Open);
        var plan = DraftPlan(milestones: 0, caseId: @case.Id);
        _ = plan.DequeueDomainEvents();

        CaseLifecyclePolicy.ActivateCarePlan(@case, plan, Now).ShouldFailWith<DomainError.RuleViolated>()
            .Rule.ShouldBe("care-plan.has-no-milestones");
        @case.Status.ShouldBe(CaseStatus.Open);
        plan.Status.ShouldBe(CarePlanStatus.Draft);
    }

    [Fact]
    public void ActivateCarePlan_PlanOfAnotherCase_ReturnsRuleViolatedAndChangesNeither()
    {
        var @case = CaseIn(CaseStatus.Open);
        var plan = PlanIn(CarePlanStatus.Draft);

        CaseLifecyclePolicy.ActivateCarePlan(@case, plan, Now).ShouldFailWith<DomainError.RuleViolated>()
            .Rule.ShouldBe("care-plan.belongs-to-another-case");
        @case.Status.ShouldBe(CaseStatus.Open);
        plan.Status.ShouldBe(CarePlanStatus.Draft);
    }

    [Theory]
    [InlineData(CaseStatus.Open, CarePlanStatus.Draft)]
    [InlineData(CaseStatus.Active, CarePlanStatus.Active)]
    [InlineData(CaseStatus.OnHold, CarePlanStatus.Active)]
    public void CloseCase_CancelsTheOpenPlan(CaseStatus caseStatus, CarePlanStatus planStatus)
    {
        var (@case, plan) = CaseWithPlan(caseStatus, planStatus);

        CaseLifecyclePolicy.CloseCase(@case, plan, CaseOutcome.GoalsMet, Now).ShouldSucceed();

        @case.ShouldSatisfyAllConditions(
            () => @case.Status.ShouldBe(CaseStatus.Closed),
            () => @case.Outcome.ShouldBe(CaseOutcome.GoalsMet),
            () => plan.Status.ShouldBe(CarePlanStatus.Canceled),
            () => plan.CancellationReason!.Value.ShouldBe(CaseLifecyclePolicy.CaseClosedReason),
            () => plan.DomainEvents.ShouldBe([new CarePlanCanceled(plan.Id, @case.Id, planStatus, Now)]));
    }

    [Theory]
    [InlineData(CarePlanStatus.Completed)]
    [InlineData(CarePlanStatus.Canceled)]
    public void CloseCase_LeavesAnEndedPlanAlone(CarePlanStatus planStatus)
    {
        var (@case, plan) = CaseWithPlan(CaseStatus.Active, planStatus);

        CaseLifecyclePolicy.CloseCase(@case, plan, CaseOutcome.GoalsMet, Now).ShouldSucceed();

        @case.Status.ShouldBe(CaseStatus.Closed);
        plan.Status.ShouldBe(planStatus);
        plan.DomainEvents.ShouldBeEmpty();
    }

    [Fact]
    public void CloseCase_WithoutPlan_ClosesTheCase()
    {
        var @case = CaseIn(CaseStatus.Open);

        CaseLifecyclePolicy.CloseCase(@case, null, CaseOutcome.AdministrativeClosure, Now).ShouldSucceed();

        @case.Status.ShouldBe(CaseStatus.Closed);
    }

    [Theory]
    [InlineData(CaseStatus.Closed)]
    [InlineData(CaseStatus.Readmitted)]
    public void CloseCase_EndedCase_ReturnsInvalidTransitionAndLeavesThePlanAlone(CaseStatus caseStatus)
    {
        var (@case, plan) = CaseWithPlan(caseStatus, CarePlanStatus.Active);

        var error = CaseLifecyclePolicy.CloseCase(@case, plan, CaseOutcome.GoalsMet, Now).ShouldFailWith<DomainError.InvalidTransition>();

        AssertUnchanged(error, "Case", @case, caseStatus, plan, CarePlanStatus.Active);
    }

    [Fact]
    public void CloseCase_UndefinedOutcome_ReturnsValidationFailedAndChangesNeither()
    {
        var (@case, plan) = CaseWithPlan(CaseStatus.Active, CarePlanStatus.Active);

        CaseLifecyclePolicy.CloseCase(@case, plan, (CaseOutcome)42, Now).ShouldFailWith<DomainError.ValidationFailed>();

        @case.Status.ShouldBe(CaseStatus.Active);
        plan.Status.ShouldBe(CarePlanStatus.Active);
    }

    [Fact]
    public void CloseCase_PlanOfAnotherCase_ReturnsRuleViolatedAndChangesNeither()
    {
        var @case = CaseIn(CaseStatus.Active);
        var plan = PlanIn(CarePlanStatus.Active);

        CaseLifecyclePolicy.CloseCase(@case, plan, CaseOutcome.GoalsMet, Now).ShouldFailWith<DomainError.RuleViolated>();

        @case.Status.ShouldBe(CaseStatus.Active);
        plan.Status.ShouldBe(CarePlanStatus.Active);
    }

    [Theory]
    [InlineData(CaseStatus.Active)]
    [InlineData(CaseStatus.OnHold)]
    public void MarkCaseReadmitted_CancelsTheActivePlan(CaseStatus caseStatus)
    {
        var (@case, plan) = CaseWithPlan(caseStatus, CarePlanStatus.Active);

        CaseLifecyclePolicy.MarkCaseReadmitted(@case, plan, Now).ShouldSucceed();

        @case.Status.ShouldBe(CaseStatus.Readmitted);
        plan.Status.ShouldBe(CarePlanStatus.Canceled);
        plan.CancellationReason!.Value.ShouldBe(CaseLifecyclePolicy.CaseReadmittedReason);
    }

    [Fact]
    public void MarkCaseReadmitted_OpenCase_ReturnsInvalidTransitionAndLeavesThePlanAlone()
    {
        var (@case, plan) = CaseWithPlan(CaseStatus.Open, CarePlanStatus.Draft);

        var error = CaseLifecyclePolicy.MarkCaseReadmitted(@case, plan, Now).ShouldFailWith<DomainError.InvalidTransition>();

        AssertUnchanged(error, "Case", @case, CaseStatus.Open, plan, CarePlanStatus.Draft);
    }

    [Fact]
    public void MarkCaseReadmitted_WithoutPlan_EndsTheCase()
    {
        var @case = CaseIn(CaseStatus.Active);

        CaseLifecyclePolicy.MarkCaseReadmitted(@case, null, Now).ShouldSucceed();

        @case.Status.ShouldBe(CaseStatus.Readmitted);
    }

    /// <summary>Creates a case and a plan for it, each moved to the given status, with their events dequeued.</summary>
    private static (Case Case, CarePlan Plan) CaseWithPlan(CaseStatus caseStatus, CarePlanStatus planStatus)
    {
        var @case = CaseIn(caseStatus);
        var plan = DraftPlan(caseId: @case.Id);
        switch (planStatus)
        {
            case CarePlanStatus.Active:
                plan.Activate(Now).ShouldSucceed();
                break;
            case CarePlanStatus.Completed:
                plan.Activate(Now).ShouldSucceed();
                foreach (var milestone in plan.Milestones)
                {
                    plan.CompleteMilestone(milestone.Id, MilestoneSource.Manual, Now).ShouldBeCase<CompletionRecorded>();
                }

                break;
            case CarePlanStatus.Canceled:
                plan.Cancel(AReason(), Now).ShouldSucceed();
                break;
            case CarePlanStatus.Draft:
                break;
            default:
                throw new ArgumentOutOfRangeException(nameof(planStatus), planStatus, null);
        }

        plan.Status.ShouldBe(planStatus);
        _ = plan.DequeueDomainEvents();
        return (@case, plan);
    }

    private static void AssertUnchanged(
        DomainError.InvalidTransition error,
        string refusedBy,
        Case @case,
        CaseStatus caseStatus,
        CarePlan plan,
        CarePlanStatus planStatus) =>
        @case.ShouldSatisfyAllConditions(
            () => error.Entity.ShouldBe(refusedBy),
            () => @case.Status.ShouldBe(caseStatus),
            () => plan.Status.ShouldBe(planStatus),
            () => @case.DomainEvents.ShouldBeEmpty(),
            () => plan.DomainEvents.ShouldBeEmpty());
}
