using CareBridge.BuildingBlocks.Security;
using Coordination.Api.Features.CreateAlertTasks;
using Coordination.Api.Features.Shared;
using Coordination.Domain.CareTasks;
using Alerts = Monitoring.Contracts;
using Published = Coordination.Contracts;

namespace Coordination.Api.Tests.Features;

/// <summary>
/// The mapping between the task's domain events and the integration events, and between monitoring's alert and the
/// domain's, without Docker: every domain value has a contract value, users become <see cref="SubjectUserIds"/>, and a
/// completion publishes <c>task-status-changed</c> then <c>task-completed</c>.
/// </summary>
public sealed class IntegrationEventMapperTests
{
    private static readonly DateTimeOffset Now = new(2026, 12, 1, 9, 0, 0, TimeSpan.Zero);

    private const string Cora = "synthetic-persona-cora";

    [Fact]
    public void Map_TheWholeLifecycle_PublishesEveryEventInOrder()
    {
        var alert = new SourceAlert(Guid.CreateVersion7(), Guid.CreateVersion7(), AlertKind.MissedMilestone, AlertSeverity.High, Now, MilestoneId: Guid.CreateVersion7());
        var task = CareTask.CreateFromAlert(alert, TaskSlaPolicy.Default, Now).Value.ShouldBeOfType<CareTask>();
        task.Start(Cora, Now.AddMinutes(1));
        task.Complete(Cora, Now.AddMinutes(2));

        var events = IntegrationEventMapper.Map(task, task.DequeueDomainEvents());

        var cora = SubjectUserIds.FromSubject(Cora);
        events.ShouldBe(
        [
            new Published.TaskCreated(task.Id, alert.CaseId, "missed-milestone-follow-up", Published.TaskPriority.High, task.DueAt, Now, alert.AlertId, alert.MilestoneId),
            new Published.TaskAssigned(task.Id, alert.CaseId, cora, Published.TaskPriority.High, task.DueAt, Now.AddMinutes(1)),
            new Published.TaskStatusChanged(task.Id, alert.CaseId, Published.CareTaskStatus.InProgress, Published.CareTaskStatus.Open, Now.AddMinutes(1)),
            new Published.TaskStatusChanged(task.Id, alert.CaseId, Published.CareTaskStatus.Completed, Published.CareTaskStatus.InProgress, Now.AddMinutes(2)),
            new Published.TaskCompleted(task.Id, alert.CaseId, cora, Now.AddMinutes(2), alert.AlertId, alert.MilestoneId),
        ]);
    }

    [Fact]
    public void ToContract_HasAValueForEveryPriorityAndStatus()
    {
        Enum.GetValues<TaskPriority>().Select(priority => IntegrationEventMapper.ToContract(priority).ToString())
            .ShouldBe(Enum.GetNames<Published.TaskPriority>());
        Enum.GetValues<CareTaskStatus>().Select(status => IntegrationEventMapper.ToContract(status).ToString())
            .ShouldBe(Enum.GetNames<Published.CareTaskStatus>());
    }

    [Fact]
    public void ToSourceAlert_HasAValueForEveryAlertTypeAndSeverity()
    {
        foreach (var type in Enum.GetValues<Alerts.AlertType>())
        {
            foreach (var severity in Enum.GetValues<Alerts.AlertSeverity>())
            {
                var alert = AlertRaisedHandler.ToSourceAlert(new Alerts.AlertRaised(Guid.CreateVersion7(), Guid.CreateVersion7(), type, severity, Now))
                    .ShouldNotBeNull();

                alert.Kind.ToString().ShouldBe(type.ToString());
                alert.Severity.ToString().ShouldBe(severity.ToString());
            }
        }
    }

    [Fact]
    public void ToSourceAlert_OfAnUnknownValue_IsNull() =>
        AlertRaisedHandler.ToSourceAlert(new Alerts.AlertRaised(Guid.CreateVersion7(), Guid.CreateVersion7(), (Alerts.AlertType)9, Alerts.AlertSeverity.Low, Now))
            .ShouldBeNull();
}
