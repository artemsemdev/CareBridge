using Wolverine;

namespace Coordination.Api.Features.DetectMissedAppointments;

/// <summary>
/// Handles a due <see cref="DetectMissedAppointment"/> from the durable local queue <see cref="MissedAppointmentQueue.Name"/>:
/// runs <see cref="MissedAppointmentDetector"/> in a scope of its own, with the host's clock. If the grace period has not
/// passed yet (the message fired early because one replica's clock runs ahead of another's), the message is scheduled
/// again for the due time.
/// </summary>
/// <remarks>
/// A Wolverine message handler. It is public, like every type in its signature, because Wolverine compiles the code that
/// calls it into another assembly. It takes no DbContext, so Wolverine wraps it in no transaction: the detector commits its
/// own unit of work through the outbox, exactly as the HTTP endpoints do, and is idempotent, so a message that runs again
/// after a crash changes nothing.
/// </remarks>
public sealed class DetectMissedAppointmentHandler
{
    /// <summary>Handles the command.</summary>
    /// <param name="message">The command.</param>
    /// <param name="scopes">Creates the scope of the check.</param>
    /// <param name="clock">The clock, at the database's precision.</param>
    /// <param name="context">The message context, to schedule the message again.</param>
    /// <param name="cancellationToken">A cancellation token.</param>
    /// <returns>A task that completes when the appointment is checked.</returns>
    public static async Task HandleAsync(
        DetectMissedAppointment message,
        IServiceScopeFactory scopes,
        TimeProvider clock,
        IMessageContext context,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(message);
        ArgumentNullException.ThrowIfNull(scopes);
        ArgumentNullException.ThrowIfNull(clock);
        ArgumentNullException.ThrowIfNull(context);

        MissCheckOutcome outcome;
        await using (var scope = scopes.CreateAsyncScope())
        {
            outcome = await scope.ServiceProvider.GetRequiredService<MissedAppointmentDetector>()
                .DetectAsync(message.AppointmentId, message.MissedAfter, clock.GetUtcNow(), cancellationToken);
        }

        if (outcome is { Kind: MissCheckOutcomeKind.NotDue, MissedAfter: { } missedAfter })
        {
            await context.ReScheduleCurrentAsync(missedAfter);
        }
    }
}
