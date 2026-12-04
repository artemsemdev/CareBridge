using Insights.Domain.Events;
using Insights.Domain.Projections;
using Insights.Domain.Queries;
using static Insights.Domain.Tests.Support.Synthetic;

namespace Insights.Domain.Tests.Queries;

/// <summary>
/// The definitions behind the dashboard and the charts, on hand-made histories: what is active, open, overdue, missed,
/// upcoming and at risk at a given time.
/// </summary>
public sealed class InsightsReadModelsTests
{
    private static readonly DateTimeOffset AsOf = new(2026, 11, 20, 12, 0, 0, TimeSpan.Zero);

    private static readonly DateOnly Today = DateOnly.FromDateTime(AsOf.UtcDateTime);

    [Fact]
    public void EmptyProjections_GiveZeros()
    {
        var dashboard = InsightsReadModels.Dashboard(new ProjectionState(), AsOf);

        dashboard.ShouldBe(new DashboardSummary(AsOf, 0, new OpenAlertCounts(0, 0, 0, 0, 0, 0), new TaskCounts(0, 0, 0), 0, 0, new ReadmissionRisk(30, 0, 0, 0)));
        InsightsReadModels.Workload(new ProjectionState(), AsOf).ShouldBeEmpty();
    }

    [Fact]
    public void ActiveCases_AreOpenActiveOrOnHold()
    {
        var events = new List<ArchivedEvent>();
        foreach (var status in Enum.GetValues<CaseStatus>())
        {
            var caseId = Guid.CreateVersion7();
            events.Add(Archived(new CaseOpened(caseId, Today.AddDays(-5), AsOf.AddDays(-5))));
            if (status != CaseStatus.Open)
            {
                events.Add(Archived(new CaseStatusChanged(caseId, status, CaseStatus.Open, AsOf.AddDays(-1))));
            }
        }

        InsightsReadModels.Dashboard(Apply(events), AsOf).ActiveCases.ShouldBe(3);
    }

    [Fact]
    public void OpenAlerts_AreCountedBySeverity_UntilResolved()
    {
        var caseId = Guid.CreateVersion7();
        var critical = Guid.CreateVersion7();
        var resolved = Guid.CreateVersion7();
        var state = Apply(
        [
            Archived(new AlertRaised(critical, caseId, AlertType.Threshold, AlertSeverity.Critical, AsOf.AddHours(-3))),
            Archived(new AlertEscalated(critical, caseId, AlertType.Threshold, AlertSeverity.Critical, AsOf.AddHours(-3), AsOf.AddHours(-2))),
            Archived(new AlertAcknowledged(critical, caseId, AlertType.Threshold, AlertSeverity.Critical, AsOf.AddHours(-3), AsOf.AddHours(-1))),
            Archived(new AlertRaised(Guid.CreateVersion7(), caseId, AlertType.Trend, AlertSeverity.Medium, AsOf.AddHours(-3))),
            Archived(new AlertRaised(resolved, caseId, AlertType.Threshold, AlertSeverity.High, AsOf.AddHours(-3))),
            Archived(new AlertResolved(resolved, caseId, AlertType.Threshold, AlertSeverity.High, AsOf.AddHours(-3), AsOf.AddHours(-1))),
        ]);

        InsightsReadModels.Dashboard(state, AsOf).OpenAlerts.ShouldBe(new OpenAlertCounts(Total: 2, Critical: 1, High: 0, Medium: 1, Low: 0, Escalated: 1));
    }

    [Fact]
    public void OverdueTasks_AreOpenTasksPastTheirDueTime_AtQueryTime()
    {
        var caseId = Guid.CreateVersion7();
        var overdue = Guid.CreateVersion7();
        var state = Apply(
        [
            Archived(new TaskCreated(overdue, caseId, "alert-follow-up", TaskPriority.Urgent, AsOf.AddMinutes(-1), AsOf.AddHours(-2))),
            Archived(new TaskCreated(Guid.CreateVersion7(), caseId, "manual", TaskPriority.Low, AsOf.AddHours(1), AsOf.AddHours(-2))),
            Archived(new TaskAssigned(overdue, caseId, Coordinators[0], TaskPriority.Urgent, AsOf.AddMinutes(-1), AsOf.AddHours(-1))),
        ]);

        InsightsReadModels.Dashboard(state, AsOf).Tasks.ShouldBe(new TaskCounts(Open: 2, Overdue: 1, Unassigned: 1));

        // The same rows an hour and a minute later: both are overdue now. No event was needed.
        InsightsReadModels.Dashboard(state, AsOf.AddMinutes(61)).Tasks.Overdue.ShouldBe(2);
    }

    [Fact]
    public void MissedMilestones_AndUpcomingAppointments_AreCounted()
    {
        var caseId = Guid.CreateVersion7();
        var carePlanId = Guid.CreateVersion7();
        var missed = Guid.CreateVersion7();
        var state = Apply(
        [
            Archived(new MilestoneMissed(missed, carePlanId, caseId, "follow-up-call", Today.AddDays(-2), AsOf.AddDays(-1))),
            Archived(new MilestoneSkipped(Guid.CreateVersion7(), carePlanId, caseId, "education", AsOf.AddDays(-1))),
            Archived(new AppointmentBooked(Guid.CreateVersion7(), caseId, AppointmentType.FollowUp, AsOf.AddDays(2), 30, AsOf.AddDays(-1))),
            Archived(new AppointmentBooked(Guid.CreateVersion7(), caseId, AppointmentType.LabWork, AsOf.AddDays(8), 30, AsOf.AddDays(-1))),
            Archived(new AppointmentBooked(Guid.CreateVersion7(), caseId, AppointmentType.LabWork, AsOf.AddHours(-1), 30, AsOf.AddDays(-1))),
        ]);

        var dashboard = InsightsReadModels.Dashboard(state, AsOf);

        dashboard.MissedMilestones.ShouldBe(1);
        dashboard.UpcomingAppointments.ShouldBe(1, "only the booked appointment in the next 7 days");
    }

    [Fact]
    public void ReadmissionRiskProxy_CountsCasesInTheWindow_ThoseAtRisk_AndTheReadmitted()
    {
        var urgentAlert = Guid.CreateVersion7();
        var missedMilestone = Guid.CreateVersion7();
        var missedAppointment = Guid.CreateVersion7();
        var quiet = Guid.CreateVersion7();
        var dischargedLongAgo = Guid.CreateVersion7();
        var readmitted = Guid.CreateVersion7();
        var appointmentId = Guid.CreateVersion7();
        var state = Apply(
        [
            Archived(new CaseOpened(urgentAlert, Today.AddDays(-3), AsOf.AddDays(-3))),
            Archived(new AlertRaised(Guid.CreateVersion7(), urgentAlert, AlertType.Threshold, AlertSeverity.High, AsOf.AddHours(-5))),
            Archived(new CaseOpened(missedMilestone, Today.AddDays(-10), AsOf.AddDays(-10))),
            Archived(new MilestoneMissed(Guid.CreateVersion7(), Guid.CreateVersion7(), missedMilestone, "follow-up-call", Today.AddDays(-2), AsOf.AddDays(-1))),
            Archived(new CaseOpened(missedAppointment, Today.AddDays(-20), AsOf.AddDays(-20))),
            Archived(new AppointmentMissed(appointmentId, missedAppointment, AppointmentType.FollowUp, AsOf.AddDays(-4), AsOf.AddDays(-4), "no-show")),
            Archived(new CaseOpened(quiet, Today.AddDays(-30), AsOf.AddDays(-30))),
            Archived(new AlertRaised(Guid.CreateVersion7(), quiet, AlertType.Threshold, AlertSeverity.Medium, AsOf.AddHours(-5))),
            Archived(new CaseOpened(dischargedLongAgo, Today.AddDays(-31), AsOf.AddDays(-31))),
            Archived(new AlertRaised(Guid.CreateVersion7(), dischargedLongAgo, AlertType.Threshold, AlertSeverity.Critical, AsOf.AddHours(-5))),
            Archived(new CaseOpened(readmitted, Today.AddDays(-12), AsOf.AddDays(-12))),
            Archived(new CaseStatusChanged(readmitted, CaseStatus.Readmitted, CaseStatus.Active, AsOf.AddDays(-2))),
        ]);

        var risk = InsightsReadModels.Dashboard(state, AsOf).ReadmissionRisk;

        // The readmitted case is not active any more, and a discharge 31 days ago is outside the window.
        risk.ShouldBe(new ReadmissionRisk(WindowDays: 30, CasesInWindow: 4, AtRiskCases: 3, ReadmittedCases: 1));
    }

    [Fact]
    public void Readmission_MoreThan30DaysAfterTheDischarge_IsNotCounted()
    {
        var caseId = Guid.CreateVersion7();
        var state = Apply(
        [
            Archived(new CaseOpened(caseId, Today.AddDays(-45), AsOf.AddDays(-45))),
            Archived(new CaseStatusChanged(caseId, CaseStatus.Readmitted, CaseStatus.Active, AsOf.AddDays(-1))),
        ]);

        InsightsReadModels.Dashboard(state, AsOf).ReadmissionRisk.ReadmittedCases.ShouldBe(0);
        ReadmissionRiskProxy.WindowStart(AsOf).ShouldBe(Today.AddDays(-30));
    }

    [Fact]
    public void Workload_ListsTheBusiestFirst_AndTheUnassignedLast()
    {
        var caseId = Guid.CreateVersion7();
        var events = new List<ArchivedEvent>();
        void Task(Guid? assignee, DateTimeOffset dueAt)
        {
            var taskId = Guid.CreateVersion7();
            events.Add(Archived(new TaskCreated(taskId, caseId, "manual", TaskPriority.Medium, dueAt, AsOf.AddDays(-1))));
            if (assignee is { } user)
            {
                events.Add(Archived(new TaskAssigned(taskId, caseId, user, TaskPriority.Medium, dueAt, AsOf.AddHours(-20))));
            }
        }

        Task(Coordinators[0], AsOf.AddHours(1));
        Task(Coordinators[1], AsOf.AddHours(-1));
        Task(Coordinators[1], AsOf.AddHours(1));
        Task(null, AsOf.AddHours(-2));
        Task(null, AsOf.AddHours(2));
        Task(null, AsOf.AddHours(3));

        InsightsReadModels.Workload(Apply(events), AsOf).ShouldBe(
        [
            new CoordinatorWorkload(Coordinators[1], OpenTasks: 2, OverdueTasks: 1),
            new CoordinatorWorkload(Coordinators[0], OpenTasks: 1, OverdueTasks: 0),
            new CoordinatorWorkload(null, OpenTasks: 3, OverdueTasks: 1),
        ]);
    }

    [Fact]
    public void TaskSla_CountsCompletionsByDay_OnTimeOrLate()
    {
        var caseId = Guid.CreateVersion7();
        var onTime = Guid.CreateVersion7();
        var late = Guid.CreateVersion7();
        var day = Today.AddDays(-1);
        var at = new DateTimeOffset(day.ToDateTime(new TimeOnly(10, 0)), TimeSpan.Zero);
        var state = Apply(
        [
            Archived(new TaskCreated(onTime, caseId, "manual", TaskPriority.Medium, at.AddHours(1), at.AddHours(-5))),
            Archived(new TaskCompleted(onTime, caseId, Coordinators[0], at)),
            Archived(new TaskCreated(late, caseId, "manual", TaskPriority.Medium, at.AddHours(-1), at.AddHours(-5))),
            Archived(new TaskStatusChanged(late, caseId, CareTaskStatus.Completed, CareTaskStatus.InProgress, at)),
        ]);

        InsightsReadModels.TaskSla(state, day.AddDays(-1), day).ShouldBe([new TaskSlaDay(day.AddDays(-1), 0, 0), new TaskSlaDay(day, 1, 1)]);
    }

    [Fact]
    public void AlertStats_HaveARowPerDayAndSeverity()
    {
        var caseId = Guid.CreateVersion7();
        var state = Apply([Archived(new AlertRaised(Guid.CreateVersion7(), caseId, AlertType.Threshold, AlertSeverity.Low, AsOf))]);

        var stats = InsightsReadModels.AlertStats(state, Today.AddDays(-1), Today);

        stats.Count.ShouldBe(8);
        stats.ShouldContain(new AlertDayStats(Today, AlertSeverity.Low, 1, 0, 0, 0));
        stats.Where(row => row != new AlertDayStats(Today, AlertSeverity.Low, 1, 0, 0, 0)).ShouldAllBe(row => row.Raised == 0);
        InsightsReadModels.Days(Today, Today.AddDays(-1)).ShouldBeEmpty();
    }
}
