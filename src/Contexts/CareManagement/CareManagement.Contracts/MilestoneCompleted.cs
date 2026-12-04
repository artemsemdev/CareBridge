using CareBridge.BuildingBlocks.Contracts;

namespace CareManagement.Contracts;

/// <summary>
/// Published when a milestone is completed: by a coordinator through the API, or by a coordination task or appointment
/// that carried the milestone's id. Completing a milestone that is already completed changes nothing and publishes
/// nothing, so a redelivered task or appointment event never publishes this event twice. A task or appointment also
/// completes a milestone that was missed (a late completion, #79): this event then follows the milestone's
/// <see cref="MilestoneMissed"/>.
/// </summary>
/// <param name="MilestoneId">The milestone.</param>
/// <param name="CarePlanId">The care plan the milestone belongs to.</param>
/// <param name="CaseId">The case.</param>
/// <param name="MilestoneCode">The milestone's code within the template.</param>
/// <param name="Source">What completed it.</param>
/// <param name="CompletedAt">When it was completed, in UTC.</param>
/// <param name="TaskId">The coordination task that completed it, when <paramref name="Source"/> is <c>Task</c>.</param>
/// <param name="AppointmentId">The appointment that completed it, when <paramref name="Source"/> is <c>Appointment</c>.</param>
[IntegrationEvent("carebridge.care-management.milestone-completed", version: 1)]
public sealed record MilestoneCompleted(
    Guid MilestoneId,
    Guid CarePlanId,
    Guid CaseId,
    string MilestoneCode,
    MilestoneCompletionSource Source,
    DateTimeOffset CompletedAt,
    Guid? TaskId = null,
    Guid? AppointmentId = null) : IIntegrationEvent;
