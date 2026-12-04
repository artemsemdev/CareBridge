using CareBridge.BuildingBlocks.Contracts;

namespace Coordination.Contracts;

/// <summary>
/// Published when an appointment took place. An appointment booked for a care plan milestone carries the milestone's
/// id, and care-management completes that milestone when it receives this event.
/// </summary>
/// <remarks>
/// The contract came before its producer (#65): care-management consumed it before coordination's appointment domain
/// existed. Coordination (#78) publishes it, in the transaction that completes the appointment, together with
/// <see cref="AppointmentStatusChanged"/>.
/// </remarks>
/// <param name="AppointmentId">The appointment.</param>
/// <param name="CaseId">The case the appointment belongs to.</param>
/// <param name="AppointmentType">What kind of appointment it was.</param>
/// <param name="CompletedAt">When the appointment was completed, in UTC.</param>
/// <param name="MilestoneId">The care-management milestone the appointment satisfies, if any.</param>
[IntegrationEvent("carebridge.coordination.appointment-completed", version: 1)]
public sealed record AppointmentCompleted(
    Guid AppointmentId,
    Guid CaseId,
    AppointmentType AppointmentType,
    DateTimeOffset CompletedAt,
    Guid? MilestoneId = null) : IIntegrationEvent;
