using Insights.Domain.Events;
using Insights.Domain.Projections;
using static Insights.Domain.Tests.Support.Synthetic;

namespace Insights.Domain.Tests.Projections;

/// <summary>What each event contributes to the projections: its timeline entry and the partial rows it merges.</summary>
public sealed class ProjectorTests
{
    private static readonly Guid CaseId = Guid.Parse("0190d000-0000-7000-8000-000000900001");

    private static readonly Guid CarePlanId = Guid.Parse("0190d000-0000-7000-8000-000000910001");

    private static readonly Guid MilestoneId = Guid.Parse("0190d000-0000-7000-8000-000000920001");

    private static readonly Guid AlertId = Guid.Parse("0190d000-0000-7000-8000-000000930001");

    private static readonly Guid TaskId = Guid.Parse("0190d000-0000-7000-8000-000000940001");

    private static readonly Guid AppointmentId = Guid.Parse("0190d000-0000-7000-8000-000000950001");

    public static TheoryData<string, string, TimelineCategory, string> Summaries => new()
    {
        { "case-opened", "case-opened", TimelineCategory.Case, "Case opened, discharged on 2026-10-30" },
        { "case-status-changed", "case-status-changed", TimelineCategory.Case, "Case moved from Open to Active" },
        { "care-plan-activated", "care-plan-activated", TimelineCategory.CarePlan, "Care plan post-discharge-chf v2 activated with 1 milestones" },
        { "milestone-completed", "milestone-completed", TimelineCategory.CarePlan, "Milestone follow-up-call completed (by a task)" },
        { "milestone-skipped", "milestone-skipped", TimelineCategory.CarePlan, "Milestone follow-up-call skipped" },
        { "milestone-missed", "milestone-missed", TimelineCategory.CarePlan, "Milestone follow-up-call missed, due on 2026-11-03" },
        { "observation-recorded", "observation-recorded", TimelineCategory.Observation, "Observation 59408-5 recorded" },
        { "alert-raised", "alert-raised", TimelineCategory.Alert, "Critical threshold alert raised (rule threshold.oxygen-saturation)" },
        { "alert-acknowledged", "alert-acknowledged", TimelineCategory.Alert, "Critical alert acknowledged" },
        { "alert-escalated", "alert-escalated", TimelineCategory.Alert, "Critical alert escalated" },
        { "alert-resolved", "alert-resolved", TimelineCategory.Alert, "Critical alert resolved" },
        { "task-created", "task-created", TimelineCategory.Task, "Task alert-follow-up created, Urgent priority, due 2026-11-01 09:00 UTC" },
        { "task-assigned", "task-assigned", TimelineCategory.Task, "Task assigned" },
        { "task-status-changed", "task-status-changed", TimelineCategory.Task, "Task moved from Open to InProgress" },
        { "task-completed", "task-completed", TimelineCategory.Task, "Task completed" },
        { "appointment-booked", "appointment-booked", TimelineCategory.Appointment, "FollowUp appointment booked for 2026-11-05 10:00 UTC" },
        { "appointment-status-changed", "appointment-status-changed", TimelineCategory.Appointment, "Appointment moved from Booked to Canceled" },
        { "appointment-completed", "appointment-completed", TimelineCategory.Appointment, "FollowUp appointment completed" },
        { "appointment-missed", "appointment-missed", TimelineCategory.Appointment, "FollowUp appointment missed (no-show)" },
        { "notification-sent", "notification-sent", TimelineCategory.Notification, "E-mail notification sent (alert-raised)" },
    };

    [Theory]
    [MemberData(nameof(Summaries))]
    public void EveryEvent_HasAPhiFreeTimelineEntry_InItsCategory(string sample, string eventType, TimelineCategory category, string summary)
    {
        var archived = Archived(Sample(sample));

        var entry = Projector.Project(archived).Timeline.ShouldNotBeNull();

        entry.EventId.ShouldBe(archived.EventId);
        entry.CaseId.ShouldBe(CaseId);
        entry.EventType.ShouldBe(eventType);
        entry.Category.ShouldBe(category);
        entry.Summary.ShouldBe(summary);
        entry.OccurredAt.ShouldBe(archived.OccurredAt);
        Projector.CategoryOf(archived.Event).ShouldBe(category);
    }

    [Fact]
    public void AlertEntries_CarryTheSeverity_AndTheAlert()
    {
        var entry = Projector.Project(Archived(Sample("alert-raised"))).Timeline.ShouldNotBeNull();

        entry.Severity.ShouldBe(AlertSeverity.Critical);
        entry.AlertId.ShouldBe(AlertId);
    }

    [Fact]
    public void NotificationWithoutACase_HasNoTimelineEntry_AndChangesNothing()
    {
        var changes = Projector.Project(Archived(new NotificationSent(Guid.CreateVersion7(), NotificationChannel.InApp, "daily-digest", Start)));

        changes.ShouldBe(new ProjectionChanges(null, null, null, null, [], null, null), new ChangesComparer());
        Projector.CategoryOf(new NotificationSent(Guid.CreateVersion7(), NotificationChannel.InApp, "daily-digest", Start)).ShouldBe(TimelineCategory.Notification);
    }

    [Fact]
    public void InAppNotification_SaysInApp()
    {
        var changes = Projector.Project(Archived(new NotificationSent(Guid.CreateVersion7(), NotificationChannel.InApp, "alert-raised", Start, CaseId, AlertId)));

        changes.Timeline.ShouldNotBeNull().Summary.ShouldBe("In-app notification sent (alert-raised)");
    }

    [Fact]
    public void LongCodes_AreCutToTheSummaryColumn()
    {
        var code = new string('x', 400);

        var entry = Projector.Project(Archived(new ObservationRecorded(Guid.CreateVersion7(), CaseId, code, Start, Start))).Timeline.ShouldNotBeNull();

        entry.Summary.Length.ShouldBe(TimelineEntry.MaxSummaryLength);
        entry.Summary.ShouldEndWith("…");
    }

    [Fact]
    public void CaseOpened_IsAnOpenCase_SinceItOpened()
    {
        var state = Projector.Project(Archived(Sample("case-opened"))).Case.ShouldNotBeNull();

        state.ShouldBe(new CaseState(CaseId, new DateOnly(2026, 10, 30), Start, CaseStatus.Open, Start, null));
        state.IsActive.ShouldBeTrue();
    }

    [Fact]
    public void Readmission_RecordsWhenTheCaseWasReadmitted()
    {
        var readmitted = new CaseStatusChanged(CaseId, CaseStatus.Readmitted, CaseStatus.Active, Start.AddDays(3));

        var state = Projector.Project(Archived(readmitted)).Case.ShouldNotBeNull();

        state.ReadmittedAt.ShouldBe(Start.AddDays(3));
        state.IsActive.ShouldBeFalse();
    }

    [Fact]
    public void CarePlanActivated_PlansEveryMilestone()
    {
        var milestones = Projector.Project(Archived(Sample("care-plan-activated"))).Milestones;

        milestones.ShouldHaveSingleItem().ShouldBe(new MilestoneState(MilestoneId, CaseId, CarePlanId, "follow-up-call", new DateOnly(2026, 11, 3), MilestoneStatus.Planned, Start));
    }

    [Theory]
    [InlineData(CompletionSource.Manual, "Milestone follow-up-call completed (manually)")]
    [InlineData(CompletionSource.Appointment, "Milestone follow-up-call completed (by an appointment)")]
    public void MilestoneCompleted_SaysHow(CompletionSource source, string summary)
    {
        var completed = new MilestoneCompleted(MilestoneId, CarePlanId, CaseId, "follow-up-call", source, Start);

        Projector.Project(Archived(completed)).Timeline.ShouldNotBeNull().Summary.ShouldBe(summary);
    }

    [Theory]
    [InlineData(AlertType.Trend, null, "Low trend alert raised")]
    [InlineData(AlertType.MissedMilestone, null, "Low missed-milestone alert raised")]
    public void AlertRaised_NamesItsKind(AlertType type, string? rule, string summary)
    {
        var raised = new AlertRaised(AlertId, CaseId, type, AlertSeverity.Low, Start, rule);

        Projector.Project(Archived(raised)).Timeline.ShouldNotBeNull().Summary.ShouldBe(summary);
    }

    [Fact]
    public void AlertEvents_CountOnTheirOwnDay()
    {
        var escalatedAt = new DateTimeOffset(2026, 11, 2, 0, 30, 0, TimeSpan.Zero);
        var escalated = new AlertEscalated(AlertId, CaseId, AlertType.Threshold, AlertSeverity.High, Start, escalatedAt);

        var day = Projector.Project(Archived(escalated)).AlertDay.ShouldNotBeNull();

        day.ShouldBe(new AlertDayStats(new DateOnly(2026, 11, 2), AlertSeverity.High, 0, 0, 1, 0));
    }

    [Fact]
    public void AlertRaised_FromABackDatedReading_CountsOnTheReadingsDay()
    {
        // The demo generator posts last week's reading today: monitoring raises the alert now, from a reading of then.
        var raisedAt = new DateTimeOffset(2026, 11, 30, 9, 15, 0, TimeSpan.Zero);
        var takenAt = new DateTimeOffset(2026, 11, 21, 7, 5, 0, TimeSpan.Zero);
        var raised = new AlertRaised(
            AlertId, CaseId, AlertType.Threshold, AlertSeverity.High, raisedAt, "threshold.heart-rate", Guid.CreateVersion7(), EffectiveAt: takenAt);

        var changes = Projector.Project(Archived(raised));

        changes.AlertDay.ShouldBe(new AlertDayStats(new DateOnly(2026, 11, 21), AlertSeverity.High, 1, 0, 0, 0));
        changes.Alert.ShouldNotBeNull().RaisedAt.ShouldBe(raisedAt, "the time to acknowledge still counts from the raise");
        changes.Timeline.ShouldNotBeNull().OccurredAt.ShouldBe(raisedAt);
    }

    [Fact]
    public void AlertRaised_WithoutAReadingTime_CountsOnTheRaiseDay()
    {
        var raisedAt = new DateTimeOffset(2026, 11, 30, 23, 59, 0, TimeSpan.Zero);
        var raised = new AlertRaised(AlertId, CaseId, AlertType.MissedMilestone, AlertSeverity.Medium, raisedAt, MilestoneId: MilestoneId);

        Projector.Project(Archived(raised)).AlertDay.ShouldBe(new AlertDayStats(new DateOnly(2026, 11, 30), AlertSeverity.Medium, 1, 0, 0, 0));
    }

    [Fact]
    public void AlertRaised_FromAReadingOfAFastDeviceClock_CountsOnTheRaiseDay()
    {
        // Monitoring accepts a reading up to five minutes ahead of its clock: such an alert must not count on the next day.
        var raisedAt = new DateTimeOffset(2026, 11, 30, 23, 58, 0, TimeSpan.Zero);
        var raised = new AlertRaised(
            AlertId, CaseId, AlertType.Threshold, AlertSeverity.High, raisedAt, "threshold.heart-rate", Guid.CreateVersion7(), EffectiveAt: raisedAt.AddMinutes(4));

        Projector.Project(Archived(raised)).AlertDay.ShouldNotBeNull().Day.ShouldBe(new DateOnly(2026, 11, 30));
    }

    [Fact]
    public void TaskReassigned_SaysSo()
    {
        var reassigned = new TaskAssigned(TaskId, CaseId, Coordinators[1], TaskPriority.High, Start.AddHours(4), Start, Coordinators[0]);

        Projector.Project(Archived(reassigned)).Timeline.ShouldNotBeNull().Summary.ShouldBe("Task reassigned");
    }

    [Fact]
    public void TaskMovedToCompleted_IsCompletedAtThatTime()
    {
        var completed = new TaskStatusChanged(TaskId, CaseId, CareTaskStatus.Completed, CareTaskStatus.InProgress, Start.AddHours(2));

        var task = Projector.Project(Archived(completed)).Task.ShouldNotBeNull();

        task.Status.ShouldBe(CareTaskStatus.Completed);
        task.CompletedAt.ShouldBe(Start.AddHours(2));
    }

    [Fact]
    public void ArchivedEvent_DescribesEveryEvent()
    {
        foreach (var sample in Summaries.Select(row => (string)row.Data.Item1))
        {
            var archived = Archived(Sample(sample));

            archived.Name.ShouldBe(sample);
            archived.CaseId.ShouldBe(CaseId);
            archived.OccurredAt.ShouldBeGreaterThanOrEqualTo(Start);
        }
    }

    /// <summary>One event of each type, about the same case, at or after <see cref="Start"/>.</summary>
    /// <param name="name">The event's short name.</param>
    /// <returns>The event.</returns>
    internal static CareEvent Sample(string name) => name switch
    {
        "case-opened" => new CaseOpened(CaseId, new DateOnly(2026, 10, 30), Start),
        "case-status-changed" => new CaseStatusChanged(CaseId, CaseStatus.Active, CaseStatus.Open, Start),
        "care-plan-activated" => new CarePlanActivated(CarePlanId, CaseId, "post-discharge-chf", 2, [new PlannedMilestone(MilestoneId, "follow-up-call", new DateOnly(2026, 11, 3))], Start),
        "milestone-completed" => new MilestoneCompleted(MilestoneId, CarePlanId, CaseId, "follow-up-call", CompletionSource.Task, Start, TaskId),
        "milestone-skipped" => new MilestoneSkipped(MilestoneId, CarePlanId, CaseId, "follow-up-call", Start),
        "milestone-missed" => new MilestoneMissed(MilestoneId, CarePlanId, CaseId, "follow-up-call", new DateOnly(2026, 11, 3), Start.AddDays(3)),
        "observation-recorded" => new ObservationRecorded(Guid.CreateVersion7(), CaseId, "59408-5", Start, Start),
        "alert-raised" => new AlertRaised(AlertId, CaseId, AlertType.Threshold, AlertSeverity.Critical, Start, "threshold.oxygen-saturation", Guid.CreateVersion7()),
        "alert-acknowledged" => new AlertAcknowledged(AlertId, CaseId, AlertType.Threshold, AlertSeverity.Critical, Start, Start.AddMinutes(5)),
        "alert-escalated" => new AlertEscalated(AlertId, CaseId, AlertType.Threshold, AlertSeverity.Critical, Start, Start.AddMinutes(15)),
        "alert-resolved" => new AlertResolved(AlertId, CaseId, AlertType.Threshold, AlertSeverity.Critical, Start, Start.AddHours(1)),
        "task-created" => new TaskCreated(TaskId, CaseId, "alert-follow-up", TaskPriority.Urgent, Start.AddHours(1), Start, AlertId),
        "task-assigned" => new TaskAssigned(TaskId, CaseId, Coordinators[0], TaskPriority.Urgent, Start.AddHours(1), Start.AddMinutes(2)),
        "task-status-changed" => new TaskStatusChanged(TaskId, CaseId, CareTaskStatus.InProgress, CareTaskStatus.Open, Start.AddMinutes(10)),
        "task-completed" => new TaskCompleted(TaskId, CaseId, Coordinators[0], Start.AddMinutes(40), AlertId),
        "appointment-booked" => new AppointmentBooked(AppointmentId, CaseId, AppointmentType.FollowUp, new DateTimeOffset(2026, 11, 5, 10, 0, 0, TimeSpan.Zero), 30, Start),
        "appointment-status-changed" => new AppointmentStatusChanged(AppointmentId, CaseId, AppointmentStatus.Canceled, AppointmentStatus.Booked, Start.AddDays(1)),
        "appointment-completed" => new AppointmentCompleted(AppointmentId, CaseId, AppointmentType.FollowUp, Start.AddDays(4)),
        "appointment-missed" => new AppointmentMissed(AppointmentId, CaseId, AppointmentType.FollowUp, Start.AddDays(4), Start.AddDays(4).AddMinutes(15), "no-show"),
        "notification-sent" => new NotificationSent(Guid.CreateVersion7(), NotificationChannel.Email, "alert-raised", Start, CaseId, AlertId),
        _ => throw new ArgumentOutOfRangeException(nameof(name), name, "No sample of that event."),
    };

    private sealed class ChangesComparer : IEqualityComparer<ProjectionChanges>
    {
        public bool Equals(ProjectionChanges? x, ProjectionChanges? y) =>
            x is not null && y is not null && x with { Milestones = [] } == y with { Milestones = [] } && x.Milestones.SequenceEqual(y.Milestones);

        public int GetHashCode(ProjectionChanges obj) => 0;
    }
}
