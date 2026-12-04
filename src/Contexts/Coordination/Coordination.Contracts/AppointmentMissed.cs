using CareBridge.BuildingBlocks.Contracts;

namespace Coordination.Contracts;

/// <summary>
/// Published once per appointment when it is missed: a coordinator marked it a no-show, or it was still booked, with no
/// completion recorded, its grace period after the start (coordination's scheduled missed-appointment check, #78). The
/// second case does not close the appointment: it may still be completed or marked a no-show, and neither publishes this
/// event again.
/// </summary>
/// <param name="AppointmentId">The appointment.</param>
/// <param name="CaseId">The case the appointment belongs to.</param>
/// <param name="AppointmentType">What kind of appointment it is.</param>
/// <param name="ScheduledAt">When it was to start, in UTC.</param>
/// <param name="MissedAt">When it was found missed, in UTC.</param>
/// <param name="ReasonCode">
/// Why: <c>no-show</c> (a coordinator marked it) or <c>not-completed</c> (still booked after the grace period). A code set,
/// so a new reason is an additive change.
/// </param>
/// <param name="MilestoneId">The care-management milestone the appointment was to fulfil, if any.</param>
[IntegrationEvent("carebridge.coordination.appointment-missed", version: 1)]
public sealed record AppointmentMissed(
    Guid AppointmentId,
    Guid CaseId,
    AppointmentType AppointmentType,
    DateTimeOffset ScheduledAt,
    DateTimeOffset MissedAt,
    string ReasonCode,
    Guid? MilestoneId = null) : IIntegrationEvent;
