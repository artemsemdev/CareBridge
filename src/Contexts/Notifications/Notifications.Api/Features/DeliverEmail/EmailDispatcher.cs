using CareBridge.BuildingBlocks.Messaging;
using Microsoft.EntityFrameworkCore;
using Notifications.Api.Features.Shared;
using Notifications.Api.Infrastructure.Email;
using Notifications.Api.Infrastructure.Persistence;
using Notifications.Api.Infrastructure.Telemetry;
using Notifications.Domain.Delivery;
using Notifications.Domain.Routing;

namespace Notifications.Api.Features.DeliverEmail;

/// <summary>
/// Makes one attempt to send the e-mail of a notification, after the notification was committed: hands it to the
/// <see cref="IEmailSender"/>, then commits the outcome. Accepted: the notification is <c>Sent</c> and its
/// <c>notification-sent</c> is published through the outbox. Refused or failed: the attempt is recorded, and the
/// <see cref="EmailRetrySchedule"/> gives the time of the next one, or none, which leaves the notification <c>Failed</c>.
/// </summary>
/// <remarks>
/// <para>
/// The in-app notifications of the same alert were committed before any e-mail was tried, so a failing provider never
/// loses or delays them. A notification that is not pending any more (sent, or given up) is left alone, so a message that
/// runs again after a crash changes nothing.
/// </para>
/// <para>
/// <b>At least once.</b> The send and the commit cannot be one transaction: if the host stops after the provider accepted
/// the e-mail and before the commit, the message runs again and the e-mail is sent a second time. The
/// <c>X-CareBridge-Notification-Id</c> header lets a mailbox or a support engineer recognize the copy.
/// </para>
/// </remarks>
/// <param name="db">The context.</param>
/// <param name="sender">The e-mail provider.</param>
/// <param name="schedule">The retry schedule.</param>
/// <param name="events">Stages <c>notification-sent</c> in the outbox.</param>
/// <param name="unitOfWork">Commits the notification and the outbox together.</param>
/// <param name="metrics">The context's metrics.</param>
/// <param name="logger">The logger.</param>
internal sealed partial class EmailDispatcher(
    NotificationsDbContext db,
    IEmailSender sender,
    EmailRetrySchedule schedule,
    IIntegrationEventPublisher events,
    IUnitOfWork unitOfWork,
    NotificationsMetrics metrics,
    ILogger<EmailDispatcher> logger)
{
    /// <summary>Sends the e-mail of a notification once, and records the outcome.</summary>
    /// <param name="notificationId">The e-mail notification.</param>
    /// <param name="now">Gets the current time, at the database's precision.</param>
    /// <param name="cancellationToken">A cancellation token.</param>
    /// <returns>The outcome; a retry time when the attempt failed and another one is due.</returns>
    public async Task<EmailAttempt> DispatchAsync(Guid notificationId, Func<DateTimeOffset> now, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(now);

        using var activity = NotificationsTelemetry.ActivitySource.StartActivity("SendNotificationEmail");
        activity?.SetTag(NotificationsTelemetry.NotificationIdAttribute, notificationId);

        var notification = await db.Notifications.SingleOrDefaultAsync(candidate => candidate.Id == notificationId, cancellationToken);
        if (notification is null)
        {
            LogUnknown(notificationId);
            return EmailAttempt.Skipped;
        }

        if (notification.Channel != NotificationChannel.Email || notification.Status != DeliveryStatus.Pending || notification.EmailAddress is null)
        {
            return EmailAttempt.Skipped;
        }

        try
        {
            await sender.SendAsync(new EmailMessage(notification.EmailAddress, notification.Subject, notification.Body, notification.Id), cancellationToken);
        }
        catch (Exception exception) when (exception is not OperationCanceledException || !cancellationToken.IsCancellationRequested)
        {
            return await RecordFailureAsync(notification, now(), exception, cancellationToken);
        }

        if (notification.MarkSent(now()).Error is { } error)
        {
            // Unreachable: the notification was a pending e-mail a moment ago, and this scope is the only writer.
            throw new InvalidOperationException($"Notification {notification.Id} could not be marked sent: {error}.");
        }

        await events.PublishAllAsync(IntegrationEventMapper.Map(notification, notification.DequeueDomainEvents()), cancellationToken);
        await unitOfWork.CommitAsync(cancellationToken);
        metrics.Delivered(NotificationChannel.Email);
        LogSent(notification.Id, notification.Kind, notification.SourceId);
        return EmailAttempt.Sent;
    }

    private async Task<EmailAttempt> RecordFailureAsync(Notification notification, DateTimeOffset failedAt, Exception exception, CancellationToken cancellationToken)
    {
        if (notification.RecordFailedAttempt(failedAt, schedule) is not FailedAttempt attempt)
        {
            throw new InvalidOperationException($"Notification {notification.Id} could not record a failed attempt.", exception);
        }

        await unitOfWork.CommitAsync(cancellationToken);
        if (attempt.RetryAt is { } retryAt)
        {
            metrics.EmailAttemptFailed(EmailAttemptOutcome.Retried);
            LogRetrying(exception, notification.Id, attempt.Attempts, retryAt);
            return EmailAttempt.Retry(retryAt);
        }

        metrics.EmailAttemptFailed(EmailAttemptOutcome.GaveUp);
        LogGaveUp(exception, notification.Id, attempt.Attempts);
        return EmailAttempt.GaveUp;
    }

    [LoggerMessage(Level = LogLevel.Warning, Message = "Notification {NotificationId} is queued for e-mail but does not exist; the message is dropped.")]
    private partial void LogUnknown(Guid notificationId);

    [LoggerMessage(Level = LogLevel.Information, Message = "Sent the e-mail of notification {NotificationId} for {Kind} of {SourceId}.")]
    private partial void LogSent(Guid notificationId, NotificationKind kind, Guid sourceId);

    [LoggerMessage(Level = LogLevel.Warning, Message = "Attempt {Attempts} to send the e-mail of notification {NotificationId} failed; the next attempt is at {RetryAt}.")]
    private partial void LogRetrying(Exception exception, Guid notificationId, int attempts, DateTimeOffset retryAt);

    [LoggerMessage(Level = LogLevel.Error, Message = "The e-mail of notification {NotificationId} failed {Attempts} times and is given up; the in-app notifications are not affected.")]
    private partial void LogGaveUp(Exception exception, Guid notificationId, int attempts);
}

/// <summary>The outcome of one e-mail attempt.</summary>
/// <param name="Kind">What happened.</param>
/// <param name="RetryAt">When to try again, for <see cref="EmailAttemptKind.Retry"/>.</param>
internal sealed record EmailAttempt(EmailAttemptKind Kind, DateTimeOffset? RetryAt = null)
{
    /// <summary>The provider accepted the e-mail.</summary>
    public static readonly EmailAttempt Sent = new(EmailAttemptKind.Sent);

    /// <summary>Nothing to send: the notification is unknown, sent, or given up.</summary>
    public static readonly EmailAttempt Skipped = new(EmailAttemptKind.Skipped);

    /// <summary>The attempt failed, and the schedule has no further attempt.</summary>
    public static readonly EmailAttempt GaveUp = new(EmailAttemptKind.GaveUp);

    /// <summary>The attempt failed; try again at <paramref name="retryAt"/>.</summary>
    /// <param name="retryAt">The retry time.</param>
    /// <returns>The outcome.</returns>
    public static EmailAttempt Retry(DateTimeOffset retryAt) => new(EmailAttemptKind.Retry, retryAt);
}

/// <summary>What one e-mail attempt did.</summary>
internal enum EmailAttemptKind
{
    /// <summary>Sent.</summary>
    Sent,

    /// <summary>Nothing to do.</summary>
    Skipped,

    /// <summary>Failed; retried later.</summary>
    Retry,

    /// <summary>Failed for the last time.</summary>
    GaveUp,
}
