using Wolverine;

namespace Notifications.Api.Features.DeliverEmail;

/// <summary>
/// Handles a <see cref="SendNotificationEmail"/> from the durable local queue <see cref="EmailDeliveryQueue.Name"/>: runs
/// the <see cref="EmailDispatcher"/> in a scope of its own, and when the attempt failed and the schedule has another,
/// schedules the same message again for the retry time. The envelope waits in the message store meanwhile, so the retry
/// survives a restart.
/// </summary>
/// <remarks>
/// A Wolverine message handler. It is public, like every type in its signature, because Wolverine compiles the code that
/// calls it into another assembly. It takes no DbContext, so Wolverine wraps it in no transaction: the dispatcher commits
/// its own unit of work through the outbox, and only after the provider answered.
/// </remarks>
public sealed class SendNotificationEmailHandler
{
    /// <summary>Handles the command.</summary>
    /// <param name="message">The command.</param>
    /// <param name="scopes">Creates the scope of the attempt.</param>
    /// <param name="clock">The clock, at the database's precision.</param>
    /// <param name="context">The message context, to schedule the message again.</param>
    /// <param name="cancellationToken">A cancellation token.</param>
    /// <returns>A task that completes when the attempt is recorded.</returns>
    public static async Task HandleAsync(
        SendNotificationEmail message,
        IServiceScopeFactory scopes,
        TimeProvider clock,
        IMessageContext context,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(message);
        ArgumentNullException.ThrowIfNull(scopes);
        ArgumentNullException.ThrowIfNull(clock);
        ArgumentNullException.ThrowIfNull(context);

        EmailAttempt attempt;
        await using (var scope = scopes.CreateAsyncScope())
        {
            attempt = await scope.ServiceProvider.GetRequiredService<EmailDispatcher>()
                .DispatchAsync(message.NotificationId, clock.GetUtcNow, cancellationToken);
        }

        if (attempt is { Kind: EmailAttemptKind.Retry, RetryAt: { } retryAt })
        {
            await context.ReScheduleCurrentAsync(retryAt);
        }
    }
}
