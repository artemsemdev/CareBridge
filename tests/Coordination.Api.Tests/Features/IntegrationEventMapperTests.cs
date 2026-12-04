using CareBridge.BuildingBlocks.Security;
using Coordination.Api.Features.CreateAlertTasks;
using Coordination.Api.Features.Shared;
using Coordination.Domain.Appointments;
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

    [Fact]
    public void Map_TheAppointmentLifecycle_PublishesBookedCompletedAndNoProposal()
    {
        var caseId = Guid.CreateVersion7();
        var milestoneId = Guid.CreateVersion7();
        var start = Now.AddDays(2);
        var appointment = Appointment.Propose(caseId, AppointmentType.LabWork, start, 20, "Synthetic Lab", milestoneId, Now).Value.ShouldBeOfType<Appointment>();
        appointment.Book(Cora, MissedAppointmentPolicy.Default, Now.AddMinutes(1));
        appointment.DetectMissed(appointment.MissedAfter!.Value, appointment.MissedAfter!.Value);
        appointment.Complete(Cora, start.AddHours(5));

        var events = IntegrationEventMapper.Map(appointment, appointment.DequeueDomainEvents());

        events.ShouldBe(
        [
            new Published.AppointmentStatusChanged(appointment.Id, caseId, Published.AppointmentStatus.Booked, Published.AppointmentStatus.Proposed, Now.AddMinutes(1)),
            new Published.AppointmentBooked(appointment.Id, caseId, Published.AppointmentType.LabWork, start, 20, Now.AddMinutes(1), milestoneId),
            new Published.AppointmentMissed(appointment.Id, caseId, Published.AppointmentType.LabWork, start, start.AddHours(4), "not-completed", milestoneId),
            new Published.AppointmentStatusChanged(appointment.Id, caseId, Published.AppointmentStatus.Completed, Published.AppointmentStatus.Booked, start.AddHours(5)),
            new Published.AppointmentCompleted(appointment.Id, caseId, Published.AppointmentType.LabWork, start.AddHours(5), milestoneId),
        ]);
    }

    [Fact]
    public void Map_ANoShow_PublishesTheStatusChangeThenTheMiss()
    {
        var appointment = Appointment.Propose(Guid.CreateVersion7(), AppointmentType.FollowUp, Now.AddDays(1), null, null, null, Now).Value.ShouldBeOfType<Appointment>();
        appointment.Book(Cora, MissedAppointmentPolicy.Default, Now);
        appointment.DequeueDomainEvents();
        appointment.MarkNoShow(Cora, Now.AddDays(1).AddMinutes(30));

        var events = IntegrationEventMapper.Map(appointment, appointment.DequeueDomainEvents());

        events.Count.ShouldBe(2);
        events[0].ShouldBeOfType<Published.AppointmentStatusChanged>().Status.ShouldBe(Published.AppointmentStatus.NoShow);
        var missed = events[1].ShouldBeOfType<Published.AppointmentMissed>();
        missed.ReasonCode.ShouldBe("no-show");
        missed.MilestoneId.ShouldBeNull();
    }

    [Fact]
    public void ToContract_HasAValueForEveryAppointmentTypeAndStatus()
    {
        Enum.GetValues<AppointmentType>().Select(type => IntegrationEventMapper.ToContract(type).ToString())
            .ShouldBe(Enum.GetNames<Published.AppointmentType>());
        Enum.GetValues<AppointmentStatus>().Select(status => IntegrationEventMapper.ToContract(status).ToString())
            .ShouldBe(Enum.GetNames<Published.AppointmentStatus>());
    }
}
