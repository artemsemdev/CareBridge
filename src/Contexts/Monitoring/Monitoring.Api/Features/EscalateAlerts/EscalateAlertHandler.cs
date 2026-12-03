using Wolverine;

namespace Monitoring.Api.Features.EscalateAlerts;

/// <summary>
/// Handles a due <see cref="EscalateAlert"/> from the durable local queue <see cref="AlertEscalationQueue.Name"/>: runs
/// <see cref="AlertEscalator"/> in a scope of its own, with the host's clock. If the alert is not due yet (the message
/// fired early because one replica's clock runs ahead of another's), the message is scheduled again for the due time.
/// </summary>
/// <remarks>
/// A Wolverine message handler. It is public, like every type in its signature, because Wolverine compiles the code that
/// calls it into another assembly. It takes no DbContext, so Wolverine wraps it in no transaction: the escalator commits
/// its own unit of work through the outbox, exactly as the HTTP endpoints do, and is idempotent, so a message that runs
/// again after a crash changes nothing.
/// </remarks>
public sealed class EscalateAlertHandler
{
    /// <summary>Handles the command.</summary>
    /// <param name="message">The command.</param>
    /// <param name="scopes">Creates the scope of the escalation.</param>
    /// <param name="clock">The clock, at the database's precision.</param>
    /// <param name="context">The message context, to schedule the message again.</param>
    /// <param name="cancellationToken">A cancellation token.</param>
    /// <returns>A task that completes when the alert is handled.</returns>
    public static async Task HandleAsync(
        EscalateAlert message,
        IServiceScopeFactory scopes,
        TimeProvider clock,
        IMessageContext context,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(message);
        ArgumentNullException.ThrowIfNull(scopes);
        ArgumentNullException.ThrowIfNull(clock);
        ArgumentNullException.ThrowIfNull(context);

        EscalationOutcome outcome;
        await using (var scope = scopes.CreateAsyncScope())
        {
            outcome = await scope.ServiceProvider.GetRequiredService<AlertEscalator>()
                .EscalateAsync(message.AlertId, clock.GetUtcNow(), cancellationToken);
        }

        if (outcome is { Kind: EscalationOutcomeKind.NotDue, DueAt: { } dueAt })
        {
            await context.ReScheduleCurrentAsync(dueAt);
        }
    }
}
