using CareManagement.Api.Infrastructure.Persistence;
using CareManagement.Api.Infrastructure.Telemetry;
using CareManagement.Domain.CarePlans;
using Coordination.Contracts;
using Wolverine;

namespace CareManagement.Api.Features.CompleteMilestoneFromCoordination;

/// <summary>
/// Handles <see cref="TaskCompleted"/> from coordination (care-management's subscription on
/// <c>carebridge.coordination.task-completed.v1</c>): a task that carries a milestone id completes that milestone, with
/// the task as its source, and publishes <c>milestone-completed</c> (<see cref="CoordinationMilestoneCompletion"/>).
/// </summary>
/// <remarks>
/// A Wolverine message handler. It is public, like every type in its signature, because Wolverine compiles the code
/// that calls it into another assembly. Taking the <see cref="CareManagementDbContext"/> makes Wolverine run it in one
/// transaction with the inbox and the outbox.
/// </remarks>
public sealed class TaskCompletedHandler
{
    /// <summary>Handles the event.</summary>
    /// <param name="message">The event.</param>
    /// <param name="db">The context, in the handler's transaction.</param>
    /// <param name="metrics">The context's metrics.</param>
    /// <param name="logger">The logger.</param>
    /// <param name="clock">The clock.</param>
    /// <param name="cancellationToken">A cancellation token.</param>
    /// <returns>The integration events to publish: <c>milestone-completed</c>, or none.</returns>
    public static Task<OutgoingMessages> HandleAsync(
        TaskCompleted message,
        CareManagementDbContext db,
        CareManagementMetrics metrics,
        ILogger<TaskCompletedHandler> logger,
        TimeProvider clock,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(message);
        ArgumentNullException.ThrowIfNull(clock);

        return CoordinationMilestoneCompletion.CompleteAsync(
            new CoordinationCompletion(MilestoneSourceKind.Task, message.TaskId, message.CaseId, message.MilestoneId),
            db,
            metrics,
            logger,
            clock.GetUtcNow(),
            cancellationToken);
    }
}
