using Coordination.Domain.CareTasks;
using Coordination.Domain.Common;
using Coordination.Domain.Tests.Support;

namespace Coordination.Domain.Tests.CareTasks;

/// <summary>Creating a task: from an alert (type, priority, SLA, milestone) and by a coordinator (validation, due date).</summary>
public sealed class CareTaskCreationTests
{
    [Fact]
    public void CreateFromAlert_OpensAnUnassignedFollowUpTask_DueTheSlaAfterTheAlertWasRaised()
    {
        var alert = Synthetic.ThresholdAlert(AlertSeverity.Critical);

        var task = CareTask.CreateFromAlert(alert, TaskSlaPolicy.Default, Synthetic.Now).ShouldSucceed();

        task.ShouldSatisfyAllConditions(
            () => task.CaseId.ShouldBe(Synthetic.CaseId),
            () => task.AlertId.ShouldBe(Synthetic.AlertId),
            () => task.MilestoneId.ShouldBeNull(),
            () => task.Type.ShouldBe(TaskType.AlertFollowUp),
            () => task.Priority.ShouldBe(TaskPriority.Urgent),
            () => task.Status.ShouldBe(CareTaskStatus.Open),
            () => task.AssigneeId.ShouldBeNull(),
            () => task.DueAt.ShouldBe(alert.RaisedAt + TaskSlaPolicy.Default.Urgent),
            () => task.OpenedAt.ShouldBe(Synthetic.Now),
            () => task.Title.ShouldBe("Review Critical threshold alert: threshold.heart-rate"),
            () => task.Id.Version.ShouldBe(7),
            () => task.DomainEvents.ShouldBe([new CareTaskOpened(task.Id, Synthetic.Now)]));
    }

    [Fact]
    public void CreateFromAlert_OfAMissedMilestone_CarriesTheMilestone()
    {
        var task = CareTask.CreateFromAlert(Synthetic.MissedMilestoneAlert(), TaskSlaPolicy.Default, Synthetic.Now).ShouldSucceed();

        task.Type.ShouldBe(TaskType.MissedMilestoneFollowUp);
        task.MilestoneId.ShouldBe(Synthetic.MilestoneId);
        task.Title.ShouldBe("Follow up on missed milestone");
        task.Description.ShouldContain("completing this task reports the milestone to care management");
    }

    [Fact]
    public void CreateFromAlert_OfAThresholdAlert_DropsAMilestoneTheAlertShouldNotHave()
    {
        var alert = Synthetic.ThresholdAlert() with { MilestoneId = Synthetic.MilestoneId };

        CareTask.CreateFromAlert(alert, TaskSlaPolicy.Default, Synthetic.Now).ShouldSucceed().MilestoneId.ShouldBeNull();
    }

    public static TheoryData<SourceAlert, string> InvalidAlerts => new()
    {
        { Synthetic.ThresholdAlert() with { AlertId = Guid.Empty }, "alertId" },
        { Synthetic.ThresholdAlert() with { CaseId = Guid.Empty }, "caseId" },
        { Synthetic.ThresholdAlert() with { Kind = (AlertKind)9 }, "alertType" },
        { Synthetic.ThresholdAlert() with { Severity = (AlertSeverity)9 }, "severity" },
        { Synthetic.MissedMilestoneAlert() with { MilestoneId = null }, "milestoneId" },
        { Synthetic.MissedMilestoneAlert() with { MilestoneId = Guid.Empty }, "milestoneId" },
    };

    [Theory]
    [MemberData(nameof(InvalidAlerts))]
    public void CreateFromAlert_RefusesAnAlertThatBreaksTheContract(SourceAlert alert, string field) =>
        CareTask.CreateFromAlert(alert, TaskSlaPolicy.Default, Synthetic.Now).ShouldFailOn(field);

    [Fact]
    public void CreateManual_WithoutDueDate_IsDueThePrioritysSlaFromNow()
    {
        var task = CareTask.CreateManual(Synthetic.CaseId, "  Call the patient  ", "  Confirm.  ", TaskPriority.High, null, TaskSlaPolicy.Default, Synthetic.Now)
            .ShouldSucceed();

        task.ShouldSatisfyAllConditions(
            () => task.Type.ShouldBe(TaskType.Manual),
            () => task.Title.ShouldBe("Call the patient"),
            () => task.Description.ShouldBe("Confirm."),
            () => task.AlertId.ShouldBeNull(),
            () => task.DueAt.ShouldBe(Synthetic.Now + TaskSlaPolicy.Default.High),
            () => task.DomainEvents.ShouldBe([new CareTaskOpened(task.Id, Synthetic.Now)]));
    }

    [Fact]
    public void CreateManual_KeepsItsOwnDueDate_AndAnEmptyDescription()
    {
        var due = Synthetic.Now.AddDays(3);

        var task = CareTask.CreateManual(Synthetic.CaseId, "Call", null, TaskPriority.Low, due, TaskSlaPolicy.Default, Synthetic.Now).ShouldSucceed();

        task.DueAt.ShouldBe(due);
        task.Description.ShouldBeEmpty();
    }

    public static TheoryData<string?, string?, int, int?, string> InvalidManualTasks => new()
    {
        { null, null, 1, null, "title" },
        { "   ", null, 1, null, "title" },
        { new string('t', CareTask.MaxTitleLength + 1), null, 1, null, "title" },
        { "Call", new string('d', CareTask.MaxDescriptionLength + 1), 1, null, "description" },
        { "Call", null, 9, null, "priority" },
        { "Call", null, 1, 0, "dueAt" },
        { "Call", null, 1, -60, "dueAt" },
        { "Call", null, 1, (366 * 24 * 60), "dueAt" },
    };

    [Theory]
    [MemberData(nameof(InvalidManualTasks))]
    public void CreateManual_RefusesInvalidInput(string? title, string? description, int priority, int? dueInMinutes, string field)
    {
        var due = dueInMinutes is { } minutes ? Synthetic.Now.AddMinutes(minutes) : (DateTimeOffset?)null;

        CareTask.CreateManual(Synthetic.CaseId, title, description, (TaskPriority)priority, due, TaskSlaPolicy.Default, Synthetic.Now)
            .ShouldFailOn(field);
    }

    [Fact]
    public void CreateManual_RefusesTheEmptyCase() =>
        CareTask.CreateManual(Guid.Empty, "Call", null, TaskPriority.Low, null, TaskSlaPolicy.Default, Synthetic.Now).ShouldFailOn("caseId");

    [Fact]
    public void CreateManual_AcceptsTheLongestTitleAndDescription_AndADueDateAYearAhead() =>
        CareTask.CreateManual(
                Synthetic.CaseId,
                new string('t', CareTask.MaxTitleLength),
                new string('d', CareTask.MaxDescriptionLength),
                TaskPriority.Low,
                Synthetic.Now + CareTask.MaxDueAhead,
                TaskSlaPolicy.Default,
                Synthetic.Now)
            .ShouldSucceed();

    [Fact]
    public void Factories_RequireThePolicy()
    {
        Should.Throw<ArgumentNullException>(() => CareTask.CreateFromAlert(null!, TaskSlaPolicy.Default, Synthetic.Now));
        Should.Throw<ArgumentNullException>(() => CareTask.CreateFromAlert(Synthetic.ThresholdAlert(), null!, Synthetic.Now));
        Should.Throw<ArgumentNullException>(() => CareTask.CreateManual(Synthetic.CaseId, "Call", null, TaskPriority.Low, null, null!, Synthetic.Now));
    }

    [Fact]
    public void DomainErrors_AreDistinctKinds()
    {
        DomainError[] errors =
        [
            new DomainError.ValidationFailed("f", "p"),
            new DomainError.InvalidTransition("Task", Guid.Empty, "Open", "Complete"),
            new DomainError.RuleViolated("r", "p"),
            new DomainError.NotPermitted("r", "p"),
        ];

        errors.Select(error => error.GetType()).Distinct().Count().ShouldBe(4);
    }
}
