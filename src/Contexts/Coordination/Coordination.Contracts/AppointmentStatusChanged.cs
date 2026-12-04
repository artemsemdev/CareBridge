using CareBridge.BuildingBlocks.Contracts;

namespace Coordination.Contracts;

/// <summary>
/// Published on every change of an appointment's status: booked, completed, canceled or marked a no-show. A booking also
/// publishes <see cref="AppointmentBooked"/>, a completion <see cref="AppointmentCompleted"/>.
/// </summary>
/// <param name="AppointmentId">The appointment.</param>
/// <param name="CaseId">The case the appointment belongs to.</param>
/// <param name="Status">The status after the change.</param>
/// <param name="PreviousStatus">The status before the change.</param>
/// <param name="ChangedAt">When it changed, in UTC.</param>
[IntegrationEvent("carebridge.coordination.appointment-status-changed", version: 1)]
public sealed record AppointmentStatusChanged(
    Guid AppointmentId,
    Guid CaseId,
    AppointmentStatus Status,
    AppointmentStatus PreviousStatus,
    DateTimeOffset ChangedAt) : IIntegrationEvent;
