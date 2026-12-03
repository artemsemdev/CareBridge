using CareBridge.BuildingBlocks.Testing.Time;
using Coordination.Domain.CareTasks;

namespace Coordination.Domain.Tests.Support;

/// <summary>Synthetic test data (ADR-010): a fixed instant, ids, the personas' subjects and tasks built through the public API.</summary>
internal static class Synthetic
{
    /// <summary>The current time of the tests: Thursday 2026-01-15 09:30 UTC.</summary>
    public static readonly DateTimeOffset Now = TestClock.DefaultStart;

    /// <summary>A synthetic case id.</summary>
    public static readonly Guid CaseId = new("00000000-0000-4000-8000-000000000101");

    /// <summary>A synthetic alert id.</summary>
    public static readonly Guid AlertId = new("00000000-0000-4000-8000-000000000201");

    /// <summary>A synthetic care-plan milestone id.</summary>
    public static readonly Guid MilestoneId = new("00000000-0000-4000-8000-000000000301");

    /// <summary>Cora, a care coordinator.</summary>
    public const string Cora = "synthetic-persona-cora";

    /// <summary>A second care coordinator.</summary>
    public const string Casey = "synthetic-persona-casey";

    /// <summary>A threshold alert raised ten minutes before <see cref="Now"/>.</summary>
    /// <param name="severity">Its severity.</param>
    /// <returns>The alert.</returns>
    public static SourceAlert ThresholdAlert(AlertSeverity severity = AlertSeverity.High) =>
        new(AlertId, CaseId, AlertKind.Threshold, severity, Now.AddMinutes(-10), "threshold.heart-rate");

    /// <summary>A missed-milestone alert raised ten minutes before <see cref="Now"/>.</summary>
    /// <returns>The alert.</returns>
    public static SourceAlert MissedMilestoneAlert() =>
        new(AlertId, CaseId, AlertKind.MissedMilestone, AlertSeverity.High, Now.AddMinutes(-10), MilestoneId: MilestoneId);

    /// <summary>An open, unassigned manual task, its creation event dequeued.</summary>
    /// <param name="priority">Its priority.</param>
    /// <returns>The task.</returns>
    public static CareTask OpenTask(TaskPriority priority = TaskPriority.Medium)
    {
        var task = CareTask.CreateManual(CaseId, "Call the patient", "Confirm the appointment.", priority, null, TaskSlaPolicy.Default, Now)
            .ShouldSucceed();
        task.DequeueDomainEvents();
        return task;
    }

    /// <summary>A task in a status, reached through the lifecycle by <see cref="Cora"/>, its events dequeued.</summary>
    /// <param name="status">The status.</param>
    /// <returns>The task.</returns>
    public static CareTask TaskIn(CareTaskStatus status)
    {
        var task = OpenTask();
        switch (status)
        {
            case CareTaskStatus.Open:
                break;
            case CareTaskStatus.InProgress:
                task.Start(Cora, Now).ShouldSucceed();
                break;
            case CareTaskStatus.Completed:
                task.Start(Cora, Now).ShouldSucceed();
                task.Complete(Cora, Now).ShouldSucceed();
                break;
            case CareTaskStatus.Deferred:
                task.Defer(Cora, Now).ShouldSucceed();
                break;
            case CareTaskStatus.Canceled:
                task.Cancel(Cora, Now).ShouldSucceed();
                break;
            default:
                throw new ArgumentOutOfRangeException(nameof(status), status, null);
        }

        task.Status.ShouldBe(status);
        task.DequeueDomainEvents();
        return task;
    }
}
