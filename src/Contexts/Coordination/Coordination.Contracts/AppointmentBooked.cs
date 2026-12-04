using CareBridge.BuildingBlocks.Contracts;

namespace Coordination.Contracts;

/// <summary>
/// Published when an appointment is booked: confirmed for its time. Notifications can schedule a reminder from it without
/// a lookup. It carries identifiers, the type and instants only: the location stays in coordination.
/// </summary>
/// <param name="AppointmentId">The appointment.</param>
/// <param name="CaseId">The case the appointment belongs to.</param>
/// <param name="AppointmentType">What kind of appointment it is.</param>
/// <param name="ScheduledAt">When it starts, in UTC.</param>
/// <param name="DurationMinutes">How long it takes, in minutes.</param>
/// <param name="BookedAt">When it was booked, in UTC.</param>
/// <param name="MilestoneId">The care-management milestone the appointment fulfils, if any.</param>
[IntegrationEvent("carebridge.coordination.appointment-booked", version: 1)]
public sealed record AppointmentBooked(
    Guid AppointmentId,
    Guid CaseId,
    AppointmentType AppointmentType,
    DateTimeOffset ScheduledAt,
    int DurationMinutes,
    DateTimeOffset BookedAt,
    Guid? MilestoneId = null) : IIntegrationEvent;
