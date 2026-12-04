using System.Diagnostics;
using CareBridge.BuildingBlocks.Contracts;
using CareBridge.BuildingBlocks.Messaging;
using CareBridge.BuildingBlocks.Security;
using Coordination.Domain.Appointments;
using Coordination.Domain.CareTasks;
using Coordination.Domain.Common;
using Published = Coordination.Contracts;

namespace Coordination.Api.Features.Shared;

/// <summary>
/// Maps a task's or an appointment's domain events to the context's integration events (Coordination.Contracts). Domain events are in-process
/// facts; integration events are the contract other contexts consume, PHI-minimized
/// (docs/architecture/event-contract-policy.md, section 4): identifiers, the type code, the priority, statuses and
/// instants, never the title or the description. A user is the GUID <see cref="SubjectUserIds.FromSubject"/> derives from
/// the subject, never the subject itself.
/// </summary>
/// <remarks>
/// <see cref="CareTaskOpened"/> becomes <c>task-created</c>, <see cref="CareTaskAssigned"/> <c>task-assigned</c>, and
/// <see cref="CareTaskStatusChanged"/> <c>task-status-changed</c>; a change to Completed is followed by
/// <c>task-completed</c>, with the alert and milestone ids, which care-management consumes to complete the milestone.
/// For an appointment, <see cref="AppointmentProposed"/> publishes nothing (a proposal is a draft);
/// <see cref="Domain.Appointments.AppointmentStatusChanged"/> becomes <c>appointment-status-changed</c>, followed by
/// <c>appointment-booked</c> for a booking and <c>appointment-completed</c> (with the milestone id) for a completion; and
/// <see cref="Domain.Appointments.AppointmentMissed"/> becomes <c>appointment-missed</c>. The location never leaves the
/// context.
/// </remarks>
internal static class IntegrationEventMapper
{
    /// <summary>Maps a task's domain events, in order, to the integration events they publish.</summary>
    /// <param name="task">The task, after the changes that recorded the events.</param>
    /// <param name="domainEvents">The task's dequeued domain events.</param>
    /// <returns>The integration events, in the order of the domain events.</returns>
    public static IReadOnlyList<IIntegrationEvent> Map(CareTask task, IEnumerable<IDomainEvent> domainEvents)
    {
        ArgumentNullException.ThrowIfNull(task);
        ArgumentNullException.ThrowIfNull(domainEvents);

        return [.. domainEvents.SelectMany(domainEvent => MapOne(task, domainEvent))];
    }

    /// <summary>Maps an appointment's domain events, in order, to the integration events they publish.</summary>
    /// <param name="appointment">The appointment, after the changes that recorded the events.</param>
    /// <param name="domainEvents">The appointment's dequeued domain events.</param>
    /// <returns>The integration events, in the order of the domain events.</returns>
    public static IReadOnlyList<IIntegrationEvent> Map(Appointment appointment, IEnumerable<IDomainEvent> domainEvents)
    {
        ArgumentNullException.ThrowIfNull(appointment);
        ArgumentNullException.ThrowIfNull(domainEvents);

        return [.. domainEvents.SelectMany(domainEvent => MapOne(appointment, domainEvent))];
    }

    /// <summary>Maps an appointment type to its contract copy.</summary>
    /// <param name="type">The domain's type.</param>
    /// <returns>The contract's type.</returns>
    public static Published.AppointmentType ToContract(AppointmentType type) => type switch
    {
        AppointmentType.FollowUp => Published.AppointmentType.FollowUp,
        AppointmentType.LabWork => Published.AppointmentType.LabWork,
        AppointmentType.Specialist => Published.AppointmentType.Specialist,
        _ => throw new UnreachableException($"The appointment type {type} has no contract value."),
    };

    /// <summary>Maps an appointment status to its contract copy.</summary>
    /// <param name="status">The domain's status.</param>
    /// <returns>The contract's status.</returns>
    public static Published.AppointmentStatus ToContract(AppointmentStatus status) => status switch
    {
        AppointmentStatus.Proposed => Published.AppointmentStatus.Proposed,
        AppointmentStatus.Booked => Published.AppointmentStatus.Booked,
        AppointmentStatus.Completed => Published.AppointmentStatus.Completed,
        AppointmentStatus.Canceled => Published.AppointmentStatus.Canceled,
        AppointmentStatus.NoShow => Published.AppointmentStatus.NoShow,
        _ => throw new UnreachableException($"The appointment status {status} has no contract value."),
    };

    /// <summary>Maps a priority to its contract copy.</summary>
    /// <param name="priority">The domain's priority.</param>
    /// <returns>The contract's priority.</returns>
    public static Published.TaskPriority ToContract(TaskPriority priority) => priority switch
    {
        TaskPriority.Low => Published.TaskPriority.Low,
        TaskPriority.Medium => Published.TaskPriority.Medium,
        TaskPriority.High => Published.TaskPriority.High,
        TaskPriority.Urgent => Published.TaskPriority.Urgent,
        _ => throw new UnreachableException($"The priority {priority} has no contract value."),
    };

    /// <summary>Maps a status to its contract copy.</summary>
    /// <param name="status">The domain's status.</param>
    /// <returns>The contract's status.</returns>
    public static Published.CareTaskStatus ToContract(CareTaskStatus status) => status switch
    {
        CareTaskStatus.Open => Published.CareTaskStatus.Open,
        CareTaskStatus.InProgress => Published.CareTaskStatus.InProgress,
        CareTaskStatus.Completed => Published.CareTaskStatus.Completed,
        CareTaskStatus.Deferred => Published.CareTaskStatus.Deferred,
        CareTaskStatus.Canceled => Published.CareTaskStatus.Canceled,
        _ => throw new UnreachableException($"The status {status} has no contract value."),
    };

    /// <summary>Stages integration events in the outbox of the current unit of work, in order.</summary>
    /// <param name="publisher">The publisher.</param>
    /// <param name="integrationEvents">The events.</param>
    /// <param name="cancellationToken">A cancellation token.</param>
    /// <returns>A task that completes when every event is staged.</returns>
    public static async Task PublishAllAsync(
        this IIntegrationEventPublisher publisher,
        IEnumerable<IIntegrationEvent> integrationEvents,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(publisher);
        ArgumentNullException.ThrowIfNull(integrationEvents);

        // Wolverine routes by the runtime type, so each event goes to its own topic.
        foreach (var integrationEvent in integrationEvents)
        {
            await publisher.PublishAsync(integrationEvent, cancellationToken);
        }
    }

    private static IEnumerable<IIntegrationEvent> MapOne(CareTask task, IDomainEvent domainEvent)
    {
        switch (domainEvent)
        {
            case CareTaskOpened opened:
                yield return new Published.TaskCreated(
                    task.Id,
                    task.CaseId,
                    TaskTypeCodes.CodeOf(task.Type),
                    ToContract(task.Priority),
                    task.DueAt,
                    opened.OccurredAt,
                    task.AlertId,
                    task.MilestoneId);
                break;

            case CareTaskAssigned assigned:
                yield return new Published.TaskAssigned(
                    task.Id,
                    task.CaseId,
                    SubjectUserIds.FromSubject(assigned.AssigneeId),
                    ToContract(task.Priority),
                    task.DueAt,
                    assigned.OccurredAt,
                    assigned.PreviousAssigneeId is { } previous ? SubjectUserIds.FromSubject(previous) : null);
                break;

            case CareTaskStatusChanged changed:
                yield return new Published.TaskStatusChanged(
                    task.Id, task.CaseId, ToContract(changed.To), ToContract(changed.From), changed.OccurredAt);
                if (changed.To == CareTaskStatus.Completed)
                {
                    var completedBy = task.CompletedBy
                        ?? throw new UnreachableException($"Completed task {task.Id} records no user.");
                    yield return new Published.TaskCompleted(
                        task.Id,
                        task.CaseId,
                        SubjectUserIds.FromSubject(completedBy),
                        changed.OccurredAt,
                        task.AlertId,
                        task.MilestoneId);
                }

                break;

            default:
                throw new UnreachableException($"The domain event {domainEvent.GetType().Name} has no integration event mapping.");
        }
    }

    private static IEnumerable<IIntegrationEvent> MapOne(Appointment appointment, IDomainEvent domainEvent)
    {
        switch (domainEvent)
        {
            case AppointmentProposed:
                yield break;

            case Domain.Appointments.AppointmentStatusChanged changed:
                yield return new Published.AppointmentStatusChanged(
                    appointment.Id, appointment.CaseId, ToContract(changed.To), ToContract(changed.From), changed.OccurredAt);
                if (changed.To == AppointmentStatus.Booked)
                {
                    yield return new Published.AppointmentBooked(
                        appointment.Id,
                        appointment.CaseId,
                        ToContract(appointment.Type),
                        appointment.ScheduledAt,
                        appointment.DurationMinutes,
                        changed.OccurredAt,
                        appointment.MilestoneId);
                }
                else if (changed.To == AppointmentStatus.Completed)
                {
                    yield return new Published.AppointmentCompleted(
                        appointment.Id,
                        appointment.CaseId,
                        ToContract(appointment.Type),
                        changed.OccurredAt,
                        appointment.MilestoneId);
                }

                break;

            case Domain.Appointments.AppointmentMissed missed:
                yield return new Published.AppointmentMissed(
                    appointment.Id,
                    appointment.CaseId,
                    ToContract(appointment.Type),
                    appointment.ScheduledAt,
                    missed.OccurredAt,
                    MissedReasonCodes.CodeOf(missed.Reason),
                    appointment.MilestoneId);
                break;

            default:
                throw new UnreachableException($"The domain event {domainEvent.GetType().Name} has no integration event mapping.");
        }
    }
}
