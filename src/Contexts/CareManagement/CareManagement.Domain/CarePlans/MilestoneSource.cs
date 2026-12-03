using CareManagement.Domain.Common;

namespace CareManagement.Domain.CarePlans;

/// <summary>What completed a milestone.</summary>
public enum MilestoneSourceKind
{
    /// <summary>A coordinator, through the API (#64).</summary>
    Manual,

    /// <summary>A completed task in the coordination context (<c>task-completed</c>, #65).</summary>
    Task,

    /// <summary>A completed appointment in the coordination context (<c>appointment-completed</c>, #65).</summary>
    Appointment,
}

/// <summary>
/// What completed a milestone: a coordinator, or a task or appointment identified by its id. Recorded on the
/// milestone, so a redelivered completion can be recognized.
/// </summary>
public sealed record MilestoneSource
{
    private MilestoneSource(MilestoneSourceKind kind, Guid? referenceId)
    {
        Kind = kind;
        ReferenceId = referenceId;
    }

    /// <summary>Gets a completion by a coordinator.</summary>
    public static MilestoneSource Manual { get; } = new(MilestoneSourceKind.Manual, null);

    /// <summary>Gets what completed the milestone.</summary>
    public MilestoneSourceKind Kind { get; }

    /// <summary>Gets the id of the task or appointment; <see langword="null"/> for a manual completion.</summary>
    public Guid? ReferenceId { get; }

    /// <summary>Creates the source for a completed task.</summary>
    /// <param name="taskId">The task id.</param>
    /// <returns>The source, or <see cref="DomainError.ValidationFailed"/> for an empty id.</returns>
    public static Result<MilestoneSource> FromTask(Guid taskId) => FromReference(MilestoneSourceKind.Task, taskId, "taskId");

    /// <summary>Creates the source for a completed appointment.</summary>
    /// <param name="appointmentId">The appointment id.</param>
    /// <returns>The source, or <see cref="DomainError.ValidationFailed"/> for an empty id.</returns>
    public static Result<MilestoneSource> FromAppointment(Guid appointmentId) =>
        FromReference(MilestoneSourceKind.Appointment, appointmentId, "appointmentId");

    private static Result<MilestoneSource> FromReference(MilestoneSourceKind kind, Guid referenceId, string field) =>
        referenceId == Guid.Empty
            ? new DomainError.ValidationFailed(field, "The id must not be empty.")
            : new MilestoneSource(kind, referenceId);
}
