using CareBridge.BuildingBlocks.Testing.Time;
using CareManagement.Domain.CarePlans;
using CareManagement.Domain.Cases;
using CareManagement.Domain.Common;

namespace CareManagement.Domain.Tests.Support;

/// <summary>
/// Synthetic test data (ADR-010): fixed instants, a synthetic patient reference, an ICD-10-CM code and template
/// milestones, plus helpers that drive a case, a plan or a milestone into a given status through the public API.
/// </summary>
internal static class Synthetic
{
    /// <summary>The current time of most tests: Thursday 2026-01-15 09:30 UTC.</summary>
    public static readonly DateTimeOffset Now = TestClock.DefaultStart;

    /// <summary>A time after every synthetic milestone's due date.</summary>
    public static readonly DateTimeOffset AfterAllDueDates = Now.AddDays(30);

    /// <summary>The discharge date of the synthetic case: the day before <see cref="Now"/>.</summary>
    public static readonly DateOnly DischargedOn = new(2026, 1, 14);

    public static PatientRef Patient => PatientRef.Create("PT-000101").ShouldSucceed();

    public static DiagnosisCode HeartFailure => DiagnosisCode.Create("I50.9").ShouldSucceed();

    public static DischargeDate Discharge => DischargeDate.Create(DischargedOn, Now).ShouldSucceed();

    public static TemplateRef Template => TemplateRef.Create("heart-failure", 1).ShouldSucceed();

    public static Reason AReason(string text = "Synthetic reason for a test.") => Reason.Create(text).ShouldSucceed();

    /// <summary>Gets milestone definitions due 2, 7, 14, ... days after <see cref="DischargedOn"/>.</summary>
    public static MilestoneDefinition[] Milestones(int count) =>
    [
        .. Enumerable.Range(0, count).Select(index =>
            MilestoneDefinition.DueAfterDischarge(
                    $"milestone-{index + 1}",
                    $"Synthetic milestone {index + 1}",
                    MilestoneKind.PhoneCall,
                    Discharge,
                    index == 0 ? 2 : index * 7)
                .ShouldSucceed()),
    ];

    public static Case OpenCase() => Case.Open(Patient, HeartFailure, Discharge, Now);

    /// <summary>Opens a case and moves it to <paramref name="status"/> along the shortest path.</summary>
    public static Case CaseIn(CaseStatus status)
    {
        var @case = OpenCase();
        switch (status)
        {
            case CaseStatus.Open:
                break;
            case CaseStatus.Active:
                @case.Activate(Now).ShouldSucceed();
                break;
            case CaseStatus.OnHold:
                @case.Activate(Now).ShouldSucceed();
                @case.PutOnHold(AReason(), Now).ShouldSucceed();
                break;
            case CaseStatus.Closed:
                @case.Close(CaseOutcome.GoalsMet, Now).ShouldSucceed();
                break;
            case CaseStatus.Readmitted:
                @case.Activate(Now).ShouldSucceed();
                @case.MarkReadmitted(Now).ShouldSucceed();
                break;
            default:
                throw new ArgumentOutOfRangeException(nameof(status), status, null);
        }

        @case.Status.ShouldBe(status);
        _ = @case.DequeueDomainEvents();
        return @case;
    }

    public static CarePlan DraftPlan(int milestones = 2, Guid? caseId = null) =>
        CarePlan.CreateDraft(caseId ?? Guid.CreateVersion7(Now), Template, Milestones(milestones), Now).ShouldSucceed();

    /// <summary>Creates a plan with two milestones and moves it to <paramref name="status"/>.</summary>
    public static CarePlan PlanIn(CarePlanStatus status)
    {
        var plan = DraftPlan();
        switch (status)
        {
            case CarePlanStatus.Draft:
                break;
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
            default:
                throw new ArgumentOutOfRangeException(nameof(status), status, null);
        }

        plan.Status.ShouldBe(status);
        _ = plan.DequeueDomainEvents();
        return plan;
    }

    /// <summary>
    /// Creates an active plan with two milestones and moves the first one to <paramref name="status"/>. The second
    /// stays pending, so the plan stays active.
    /// </summary>
    public static (CarePlan Plan, Milestone Milestone) ActivePlanWithFirstMilestoneIn(MilestoneStatus status)
    {
        var plan = PlanIn(CarePlanStatus.Active);
        var milestone = plan.Milestones[0];
        switch (status)
        {
            case MilestoneStatus.Pending:
                break;
            case MilestoneStatus.Due:
                plan.MarkMilestoneDue(milestone.Id, AfterAllDueDates).ShouldSucceed();
                break;
            case MilestoneStatus.Completed:
                plan.CompleteMilestone(milestone.Id, MilestoneSource.Manual, Now).ShouldBeCase<CompletionRecorded>();
                break;
            case MilestoneStatus.Missed:
                plan.MarkMilestoneDue(milestone.Id, AfterAllDueDates).ShouldSucceed();
                plan.MarkMilestoneMissed(milestone.Id, AfterAllDueDates).ShouldSucceed();
                break;
            case MilestoneStatus.Skipped:
                plan.SkipMilestone(milestone.Id, AReason(), Now).ShouldSucceed();
                break;
            default:
                throw new ArgumentOutOfRangeException(nameof(status), status, null);
        }

        milestone.Status.ShouldBe(status);
        plan.Status.ShouldBe(CarePlanStatus.Active);
        _ = plan.DequeueDomainEvents();
        return (plan, milestone);
    }
}
