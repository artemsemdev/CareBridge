using Insights.Domain.Events;
using Insights.Domain.Projections;
using static Insights.Domain.Tests.Support.Synthetic;

namespace Insights.Domain.Tests.Projections;

/// <summary>Duplicates and events that arrive out of order, case by case.</summary>
public sealed class ProjectionStateTests
{
    private static readonly Guid CaseId = Guid.Parse("0190d000-0000-7000-8000-000000900002");

    [Fact]
    public void SameEventId_IsAppliedOnce()
    {
        var raised = Archived(new AlertRaised(Guid.CreateVersion7(), CaseId, AlertType.Threshold, AlertSeverity.High, Start));
        var state = new ProjectionState();

        state.Apply(raised).ShouldBeTrue();
        state.Apply(raised).ShouldBeFalse();

        state.AppliedEvents.ShouldBe(1);
        state.Timeline.Count.ShouldBe(1);
        state.AlertDays.Values.ShouldHaveSingleItem().Raised.ShouldBe(1);
    }

    [Fact]
    public void StatusChange_BeforeCaseOpened_EndsInTheLaterStatus_WithTheDischargeDate()
    {
        var opened = Archived(new CaseOpened(CaseId, new DateOnly(2026, 10, 31), Start));
        var closed = Archived(new CaseStatusChanged(CaseId, CaseStatus.Closed, CaseStatus.Active, Start.AddDays(2)));

        var state = Apply([closed, opened]);

        state.Cases[CaseId].ShouldBe(new CaseState(CaseId, new DateOnly(2026, 10, 31), Start, CaseStatus.Closed, Start.AddDays(2), null));
    }

    [Fact]
    public void AlertResolved_BeforeRaised_IsAResolvedAlert()
    {
        var alertId = Guid.CreateVersion7();
        var raised = Archived(new AlertRaised(alertId, CaseId, AlertType.Threshold, AlertSeverity.Critical, Start, "threshold.heart-rate"));
        var resolved = Archived(new AlertResolved(alertId, CaseId, AlertType.Threshold, AlertSeverity.Critical, Start, Start.AddHours(1), "threshold.heart-rate"));

        var state = Apply([resolved, raised]);

        var alert = state.Alerts[alertId];
        alert.IsOpen.ShouldBeFalse();
        alert.ResolvedAt.ShouldBe(Start.AddHours(1));
        alert.RuleCode.ShouldBe("threshold.heart-rate");
    }

    [Fact]
    public void TaskCompleted_BeforeCreated_IsCompleted_WithItsTypeAndDueTime()
    {
        var taskId = Guid.CreateVersion7();
        var created = Archived(new TaskCreated(taskId, CaseId, "alert-follow-up", TaskPriority.High, Start.AddHours(4), Start));
        var completed = Archived(new TaskCompleted(taskId, CaseId, Coordinators[0], Start.AddHours(3)));

        var state = Apply([completed, created]);

        var task = state.Tasks[taskId];
        task.Status.ShouldBe(CareTaskStatus.Completed);
        task.TaskTypeCode.ShouldBe("alert-follow-up");
        task.DueAt.ShouldBe(Start.AddHours(4));
        task.CompletedOnTime.ShouldBe(true);
        task.IsOpen.ShouldBeFalse();
    }

    [Fact]
    public void LaterAssignment_Wins_WhicheverArrivesFirst()
    {
        var taskId = Guid.CreateVersion7();
        var first = Archived(new TaskAssigned(taskId, CaseId, Coordinators[0], TaskPriority.Medium, Start.AddHours(8), Start.AddMinutes(1)));
        var second = Archived(new TaskAssigned(taskId, CaseId, Coordinators[1], TaskPriority.Urgent, Start.AddHours(2), Start.AddMinutes(5), Coordinators[0]));

        var task = Apply([second, first]).Tasks[taskId];

        task.AssigneeUserId.ShouldBe(Coordinators[1]);
        task.Priority.ShouldBe(TaskPriority.Urgent);
        task.DueAt.ShouldBe(Start.AddHours(2));
        task.Status.ShouldBeNull("no event said what status the task is in");
        task.IsOpen.ShouldBeFalse();
    }

    [Fact]
    public void MilestoneMissed_ThenCompletedLate_IsCompleted()
    {
        var milestoneId = Guid.CreateVersion7();
        var carePlanId = Guid.CreateVersion7();
        var activated = Archived(new CarePlanActivated(carePlanId, CaseId, "post-discharge-chf", 1, [new PlannedMilestone(milestoneId, "follow-up-call", new DateOnly(2026, 11, 3))], Start));
        var missed = Archived(new MilestoneMissed(milestoneId, carePlanId, CaseId, "follow-up-call", new DateOnly(2026, 11, 3), Start.AddDays(3)));
        var completed = Archived(new MilestoneCompleted(milestoneId, carePlanId, CaseId, "follow-up-call", CompletionSource.Manual, Start.AddDays(4)));

        var milestone = Apply([completed, missed, activated]).Milestones[milestoneId];

        milestone.Status.ShouldBe(MilestoneStatus.Completed);
        milestone.DueOn.ShouldBe(new DateOnly(2026, 11, 3));
        milestone.CarePlanId.ShouldBe(carePlanId);
    }

    [Fact]
    public void AppointmentMissed_BeforeBooked_IsANoShow_WithItsSchedule()
    {
        var appointmentId = Guid.CreateVersion7();
        var scheduledAt = Start.AddDays(2);
        var booked = Archived(new AppointmentBooked(appointmentId, CaseId, AppointmentType.LabWork, scheduledAt, 20, Start));
        var noShow = Archived(new AppointmentStatusChanged(appointmentId, CaseId, AppointmentStatus.NoShow, AppointmentStatus.Booked, scheduledAt.AddMinutes(15)));
        var missed = Archived(new AppointmentMissed(appointmentId, CaseId, AppointmentType.LabWork, scheduledAt, scheduledAt.AddMinutes(15), "no-show"));

        var appointment = Apply([missed, noShow, booked]).Appointments[appointmentId];

        appointment.ShouldBe(new AppointmentState(appointmentId, CaseId, AppointmentType.LabWork, scheduledAt, AppointmentStatus.NoShow, scheduledAt.AddMinutes(15), scheduledAt.AddMinutes(15)));
    }

    [Fact]
    public void SameInstant_StatusTie_IsBrokenByTheLaterStatus_InEitherOrder()
    {
        var left = new CaseState(CaseId, null, null, CaseStatus.Active, Start, null);
        var right = new CaseState(CaseId, null, null, CaseStatus.Closed, Start, null);

        CaseState.Merge(left, right).Status.ShouldBe(CaseStatus.Closed);
        CaseState.Merge(right, left).Status.ShouldBe(CaseStatus.Closed);
    }

    [Fact]
    public void Joins_KeepWhatIsKnown()
    {
        Join.Earliest(null, Start).ShouldBe(Start);
        Join.Latest(Start, Start.AddDays(1)).ShouldBe(Start.AddDays(1));
        Join.Latest(null, null).ShouldBeNull();
        Join.Known<int>(null, 3).ShouldBe(3);
        Join.Known((string?)null, "a").ShouldBe("a");
        Join.Known("a", "b").ShouldBe("b");
        Join.KnownMember<TaskPriority>(TaskPriority.Low, null).ShouldBe(TaskPriority.Low);
        Join.LastWriterWins<CaseStatus>((null, null), (CaseStatus.Open, Start)).ShouldBe((CaseStatus.Open, Start));
        Join.LastWriterWins<CaseStatus>((CaseStatus.Open, Start), (null, null)).ShouldBe((CaseStatus.Open, Start));
    }
}
