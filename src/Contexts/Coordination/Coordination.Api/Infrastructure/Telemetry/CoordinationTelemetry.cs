using System.Diagnostics;
using System.Diagnostics.Metrics;
using CareBridge.BuildingBlocks.Observability.Metrics;
using Coordination.Domain.Appointments;
using Coordination.Domain.CareTasks;

namespace Coordination.Api.Infrastructure.Telemetry;

/// <summary>
/// The context's telemetry names. The <see cref="ActivitySource"/> and the meter are both named
/// <c>CareBridge.Coordination</c>, so ServiceDefaults exports them through its <c>CareBridge.*</c> wildcards without any
/// registration (docs/developer/observability.md).
/// </summary>
internal static class CoordinationTelemetry
{
    /// <summary>The name of the context's <see cref="ActivitySource"/> and meter.</summary>
    public const string Name = "CareBridge.Coordination";

    /// <summary>The span attribute that carries a task's id. Ids are allowed in spans, never in metric tags.</summary>
    public const string TaskIdAttribute = "carebridge.task.id";

    /// <summary>The span attribute that carries an appointment's id.</summary>
    public const string AppointmentIdAttribute = "carebridge.appointment.id";

    /// <summary>The span attribute that carries the case's id.</summary>
    public const string CaseIdAttribute = "carebridge.case.id";

    /// <summary>The span attribute that carries the id of the monitoring alert a task follows up.</summary>
    public const string AlertIdAttribute = "carebridge.alert.id";

    /// <summary>The span attribute that says whether handling an alert created its task (1) or found it (0).</summary>
    public const string TasksCreatedAttribute = "carebridge.tasks.count";

    /// <summary>Gets the context's spans: one per use case that is worth its own span in a trace.</summary>
    public static ActivitySource ActivitySource { get; } = new(Name);
}

/// <summary>
/// The context's domain metrics on the <c>CareBridge.Coordination</c> meter. Instruments follow the metric conventions
/// (<c>carebridge.&lt;things&gt;.&lt;what happened&gt;</c>, UCUM units, bounded tag values), which
/// <see cref="CareBridgeMeterExtensions"/> checks when the meter is created. Users and ids are never a tag.
/// </summary>
/// <remarks>
/// Public, like every type in a Wolverine handler's signature: Wolverine compiles the code that calls a handler into
/// another assembly.
/// </remarks>
public sealed class CoordinationMetrics
{
    /// <summary>The counter of created tasks, tagged with the task type and the priority.</summary>
    public const string TasksCreated = "carebridge.tasks.created";

    /// <summary>The counter of task lifecycle changes, tagged with the action: start, complete, defer, reopen or cancel.</summary>
    public const string TasksTransitioned = "carebridge.tasks.transitioned";

    /// <summary>The counter of assignments: an assignment, a reassignment, or a coordinator taking a task by starting it.</summary>
    public const string TasksAssigned = "carebridge.tasks.assigned";

    /// <summary>The counter of proposed appointments, tagged with the appointment type.</summary>
    public const string AppointmentsCreated = "carebridge.appointments.created";

    /// <summary>The counter of appointment lifecycle changes, tagged with the action: book, complete, cancel or mark no-show.</summary>
    public const string AppointmentsTransitioned = "carebridge.appointments.transitioned";

    /// <summary>The counter of missed appointments, tagged with the reason: no-show or not completed.</summary>
    public const string AppointmentsMissed = "carebridge.appointments.missed";

    private static readonly MetricTagKey TaskTypeTag = MetricTagKey.Create("carebridge.task.type");

    private static readonly MetricTagKey TaskPriorityTag = MetricTagKey.Create("carebridge.task.priority");

    private static readonly MetricTagKey TaskActionTag = MetricTagKey.Create("carebridge.task.action");

    private static readonly MetricTagKey AppointmentTypeTag = MetricTagKey.Create("carebridge.appointment.type");

    private static readonly MetricTagKey AppointmentActionTag = MetricTagKey.Create("carebridge.appointment.action");

    private static readonly MetricTagKey MissedReasonTag = MetricTagKey.Create("carebridge.appointment.missed_reason");

    private readonly Counter<long> _tasksCreated;

    private readonly Counter<long> _tasksTransitioned;

    private readonly Counter<long> _tasksAssigned;

    private readonly Counter<long> _appointmentsCreated;

    private readonly Counter<long> _appointmentsTransitioned;

    private readonly Counter<long> _appointmentsMissed;

    /// <summary>Initializes a new instance of the <see cref="CoordinationMetrics"/> class.</summary>
    /// <param name="meterFactory">The meter factory.</param>
    public CoordinationMetrics(IMeterFactory meterFactory)
    {
        var meter = meterFactory.CreateCareBridgeMeter(CoordinationTelemetry.Name);
        _tasksCreated = meter.CreateCareBridgeCounter(
            TasksCreated,
            "{task}",
            "Tasks created, by type (alert follow-up, missed-milestone follow-up, manual) and priority.");
        _tasksTransitioned = meter.CreateCareBridgeCounter(
            TasksTransitioned,
            "{task}",
            "Task lifecycle changes, by action: start, complete, defer, reopen or cancel.");
        _tasksAssigned = meter.CreateCareBridgeCounter(
            TasksAssigned,
            "{task}",
            "Task assignments: assigned, reassigned, or taken by the coordinator who started the task.");
        _appointmentsCreated = meter.CreateCareBridgeCounter(
            AppointmentsCreated,
            "{appointment}",
            "Appointments proposed, by type (follow-up, lab work, specialist).");
        _appointmentsTransitioned = meter.CreateCareBridgeCounter(
            AppointmentsTransitioned,
            "{appointment}",
            "Appointment lifecycle changes, by action: book, complete, cancel or mark no-show.");
        _appointmentsMissed = meter.CreateCareBridgeCounter(
            AppointmentsMissed,
            "{appointment}",
            "Appointments found missed, by reason: marked a no-show, or not completed within the grace period.");
    }

    /// <summary>Records a created task, after its transaction committed.</summary>
    /// <param name="task">The task.</param>
    public void Created(CareTask task)
    {
        ArgumentNullException.ThrowIfNull(task);

        _tasksCreated.Add(1, TaskTypeTag.With(task.Type), TaskPriorityTag.With(task.Priority));
    }

    /// <summary>Records a task lifecycle change, after its transaction committed.</summary>
    /// <param name="action">The action.</param>
    public void Transitioned(CareTaskAction action) => _tasksTransitioned.Add(1, TaskActionTag.With(action));

    /// <summary>Records assignments, after their transaction committed.</summary>
    /// <param name="count">How many.</param>
    public void Assigned(int count)
    {
        if (count > 0)
        {
            _tasksAssigned.Add(count);
        }
    }

    /// <summary>Records a proposed appointment, after its transaction committed.</summary>
    /// <param name="appointment">The appointment.</param>
    public void Created(Appointment appointment)
    {
        ArgumentNullException.ThrowIfNull(appointment);

        _appointmentsCreated.Add(1, AppointmentTypeTag.With(appointment.Type));
    }

    /// <summary>Records an appointment lifecycle change, after its transaction committed.</summary>
    /// <param name="action">The action.</param>
    public void Transitioned(AppointmentAction action) => _appointmentsTransitioned.Add(1, AppointmentActionTag.With(action));

    /// <summary>Records a missed appointment, after its transaction committed.</summary>
    /// <param name="reason">Why it counts as missed.</param>
    public void Missed(MissedReason reason) => _appointmentsMissed.Add(1, MissedReasonTag.With(reason));
}
