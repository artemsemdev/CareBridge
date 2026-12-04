namespace Insights.Domain.Events;

/// <summary>
/// Every fact insights projects: a C# 15 union, so a <c>switch</c> over it is exhaustive without a default arm, and a new
/// consumed event does not compile until every projection has decided what to do with it.
/// </summary>
public union CareEvent(
    CaseOpened,
    CaseStatusChanged,
    CarePlanActivated,
    MilestoneCompleted,
    MilestoneSkipped,
    MilestoneMissed,
    ObservationRecorded,
    AlertRaised,
    AlertAcknowledged,
    AlertResolved,
    AlertEscalated,
    TaskCreated,
    TaskAssigned,
    TaskStatusChanged,
    TaskCompleted,
    AppointmentBooked,
    AppointmentStatusChanged,
    AppointmentCompleted,
    AppointmentMissed,
    NotificationSent);

/// <summary>An event as insights archived it: its id (the message id, the unit of idempotency) and the fact.</summary>
/// <param name="EventId">The event's id: the CloudEvents and Service Bus message id. Never <see cref="Guid.Empty"/>.</param>
/// <param name="Event">The fact.</param>
public sealed record ArchivedEvent(Guid EventId, CareEvent Event)
{
    /// <summary>Gets the event's short name, the part of its type after the producing context, for example <c>alert-raised</c>.</summary>
    public string Name => Describe(Event).Name;

    /// <summary>Gets when the fact happened, by the producer's clock.</summary>
    public DateTimeOffset OccurredAt => Describe(Event).OccurredAt;

    /// <summary>Gets the case the fact belongs to; <see langword="null"/> only for a notification about no case.</summary>
    public Guid? CaseId => Describe(Event).CaseId;

    /// <summary>Returns an event's short name, the instant it happened and its case.</summary>
    /// <param name="careEvent">The event.</param>
    /// <returns>The name, the instant and the case.</returns>
    public static (string Name, DateTimeOffset OccurredAt, Guid? CaseId) Describe(CareEvent careEvent) => careEvent switch
    {
        CaseOpened e => ("case-opened", e.OpenedAt, e.CaseId),
        CaseStatusChanged e => ("case-status-changed", e.ChangedAt, e.CaseId),
        CarePlanActivated e => ("care-plan-activated", e.ActivatedAt, e.CaseId),
        MilestoneCompleted e => ("milestone-completed", e.CompletedAt, e.CaseId),
        MilestoneSkipped e => ("milestone-skipped", e.SkippedAt, e.CaseId),
        MilestoneMissed e => ("milestone-missed", e.MissedAt, e.CaseId),
        ObservationRecorded e => ("observation-recorded", e.RecordedAt, e.CaseId),
        AlertRaised e => ("alert-raised", e.RaisedAt, e.CaseId),
        AlertAcknowledged e => ("alert-acknowledged", e.AcknowledgedAt, e.CaseId),
        AlertResolved e => ("alert-resolved", e.ResolvedAt, e.CaseId),
        AlertEscalated e => ("alert-escalated", e.EscalatedAt, e.CaseId),
        TaskCreated e => ("task-created", e.CreatedAt, e.CaseId),
        TaskAssigned e => ("task-assigned", e.AssignedAt, e.CaseId),
        TaskStatusChanged e => ("task-status-changed", e.ChangedAt, e.CaseId),
        TaskCompleted e => ("task-completed", e.CompletedAt, e.CaseId),
        AppointmentBooked e => ("appointment-booked", e.BookedAt, e.CaseId),
        AppointmentStatusChanged e => ("appointment-status-changed", e.ChangedAt, e.CaseId),
        AppointmentCompleted e => ("appointment-completed", e.CompletedAt, e.CaseId),
        AppointmentMissed e => ("appointment-missed", e.MissedAt, e.CaseId),
        NotificationSent e => ("notification-sent", e.SentAt, e.CaseId),
    };
}
