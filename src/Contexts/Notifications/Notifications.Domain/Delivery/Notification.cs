using Notifications.Domain.Common;
using Notifications.Domain.Routing;

namespace Notifications.Domain.Delivery;

/// <summary>Where the delivery of a notification stands.</summary>
public enum DeliveryStatus
{
    /// <summary>An e-mail waiting for its next attempt.</summary>
    Pending,

    /// <summary>Delivered: an in-app notification from the moment it is stored, an e-mail once the provider accepted it.</summary>
    Sent,

    /// <summary>An e-mail whose every attempt failed. The in-app notification of the same event is not affected.</summary>
    Failed,
}

/// <summary>What <see cref="Notification.MarkRead"/> changed.</summary>
public enum ReadChange
{
    /// <summary>The notification was unread and is read now.</summary>
    MarkedRead,

    /// <summary>The notification was read already; nothing changed.</summary>
    AlreadyRead,
}

/// <summary>What <see cref="Notification.RecordFailedAttempt"/> decided.</summary>
/// <param name="Attempts">The attempts so far, the failed one included.</param>
/// <param name="RetryAt">When to try again, or <see langword="null"/> when the e-mail gave up (<see cref="DeliveryStatus.Failed"/>).</param>
public readonly record struct FailedAttempt(int Attempts, DateTimeOffset? RetryAt);

/// <summary>
/// Recorded when a notification is delivered: an in-app notification when it is created, an e-mail when the provider
/// accepted it. The API publishes it as <c>notification-sent</c>.
/// </summary>
/// <param name="NotificationId">The notification.</param>
/// <param name="OccurredAt">When it was delivered.</param>
public sealed record NotificationDelivered(Guid NotificationId, DateTimeOffset OccurredAt) : IDomainEvent;

/// <summary>
/// One notification to one recipient on one channel, about one source (an alert, or a missed appointment): an entry of
/// the recipient's in-app inbox, or an e-mail. A routed event gives one notification per recipient and channel
/// (<see cref="RoutingPolicy.Route"/>), so the in-app notification and the e-mail of the same event are separate rows: a
/// failed e-mail never touches the inbox.
/// </summary>
/// <remarks>
/// <para><b>In-app.</b> Delivered (<see cref="DeliveryStatus.Sent"/>) when it is created: the inbox is this table. It
/// starts unread; <see cref="MarkRead"/> sets <see cref="ReadAt"/> once, and marking it again changes nothing.</para>
/// <para><b>E-mail.</b> Created <see cref="DeliveryStatus.Pending"/> with its address; the API sends it after the commit.
/// <see cref="MarkSent"/> records the provider's acceptance, <see cref="RecordFailedAttempt"/> a failure and when to try
/// again (<see cref="EmailRetrySchedule"/>), until the last attempt fails and it is <see cref="DeliveryStatus.Failed"/>.
/// An e-mail has no read state.</para>
/// </remarks>
public sealed class Notification : AggregateRoot
{
    private Notification(
        Guid id,
        RoutedDelivery delivery,
        NotificationTrigger trigger,
        NotificationContent content,
        DateTimeOffset createdAt)
        : base(id)
    {
        RecipientKey = delivery.RecipientKey;
        Channel = delivery.Channel;
        EmailAddress = delivery.EmailAddress;
        Kind = trigger.Kind;
        SourceId = trigger.SourceId;
        CaseId = trigger.CaseId;
        Severity = (trigger as AlertTrigger)?.Severity;
        AlertType = (trigger as AlertTrigger)?.AlertType;
        Subject = content.Subject;
        Body = content.Body;
        Link = content.Link;
        CreatedAt = createdAt;
        Status = DeliveryStatus.Pending;
    }

    // For EF Core, which sets the properties through their private setters.
    private Notification()
    {
        RecipientKey = string.Empty;
        Subject = string.Empty;
        Body = string.Empty;
        Link = string.Empty;
    }

    /// <summary>Gets the recipient's user key: the subject of their token.</summary>
    public string RecipientKey { get; private set; }

    /// <summary>Gets the channel.</summary>
    public NotificationChannel Channel { get; private set; }

    /// <summary>Gets the address of an e-mail; <see langword="null"/> in-app.</summary>
    public string? EmailAddress { get; private set; }

    /// <summary>Gets what the notification is about.</summary>
    public NotificationKind Kind { get; private set; }

    /// <summary>
    /// Gets what it is about, by its id: the alert, or the appointment (<see cref="NotificationTrigger.SourceId"/>). With
    /// <see cref="Kind"/>, <see cref="RecipientKey"/> and <see cref="Channel"/>, it identifies the notification of an event.
    /// </summary>
    public Guid SourceId { get; private set; }

    /// <summary>Gets the alert it is about, or <see langword="null"/> when it is not about an alert.</summary>
    public Guid? AlertId => Kind.IsAboutAlert() ? SourceId : null;

    /// <summary>Gets the appointment it is about, or <see langword="null"/> when it is not about an appointment.</summary>
    public Guid? AppointmentId => Kind == NotificationKind.AppointmentMissed ? SourceId : null;

    /// <summary>Gets the case of the alert or appointment.</summary>
    public Guid CaseId { get; private set; }

    /// <summary>Gets the alert's severity; <see langword="null"/> when it is not about an alert.</summary>
    public Severity? Severity { get; private set; }

    /// <summary>Gets what raised the alert; <see langword="null"/> when it is not about an alert.</summary>
    public AlertType? AlertType { get; private set; }

    /// <summary>Gets the subject.</summary>
    public string Subject { get; private set; }

    /// <summary>Gets the body.</summary>
    public string Body { get; private set; }

    /// <summary>Gets the path of the SPA page it links to.</summary>
    public string Link { get; private set; }

    /// <summary>Gets when it was created.</summary>
    public DateTimeOffset CreatedAt { get; private set; }

    /// <summary>Gets where its delivery stands.</summary>
    public DeliveryStatus Status { get; private set; }

    /// <summary>Gets when it was delivered.</summary>
    public DateTimeOffset? SentAt { get; private set; }

    /// <summary>Gets when the recipient read it (in-app only).</summary>
    public DateTimeOffset? ReadAt { get; private set; }

    /// <summary>Gets how many sending attempts failed (e-mail only).</summary>
    public int FailedAttempts { get; private set; }

    /// <summary>Gets when the last sending attempt failed (e-mail only).</summary>
    public DateTimeOffset? LastFailedAt { get; private set; }

    /// <summary>Gets a value indicating whether the recipient read it.</summary>
    public bool IsRead => ReadAt is not null;

    /// <summary>
    /// Creates the notification of a routed delivery. In-app, it is delivered at once and records
    /// <see cref="NotificationDelivered"/>; an e-mail is <see cref="DeliveryStatus.Pending"/> and needs an address.
    /// </summary>
    /// <param name="delivery">The recipient and channel, from <see cref="RoutingPolicy.Route"/>.</param>
    /// <param name="trigger">The alert or missed appointment it is about.</param>
    /// <param name="content">What it says.</param>
    /// <param name="now">The current time.</param>
    /// <returns>The notification, or a validation failure.</returns>
    public static Result<Notification> Create(RoutedDelivery delivery, NotificationTrigger trigger, NotificationContent content, DateTimeOffset now)
    {
        ArgumentNullException.ThrowIfNull(delivery);
        ArgumentNullException.ThrowIfNull(trigger);
        ArgumentNullException.ThrowIfNull(content);

        if (string.IsNullOrWhiteSpace(delivery.RecipientKey) || delivery.RecipientKey.Length > RoutingPolicy.MaxUserKeyLength)
        {
            return new DomainError.ValidationFailed("recipientKey", $"The recipient key must have 1 to {RoutingPolicy.MaxUserKeyLength} characters.");
        }

        if (ValidateTrigger(trigger) is { } refused)
        {
            return refused;
        }

        switch (delivery.Channel)
        {
            case NotificationChannel.InApp when delivery.EmailAddress is not null:
                return new DomainError.ValidationFailed("emailAddress", "An in-app notification has no e-mail address.");
            case NotificationChannel.Email when string.IsNullOrWhiteSpace(delivery.EmailAddress) || delivery.EmailAddress.Length > RoutingPolicy.MaxEmailAddressLength:
                return new DomainError.ValidationFailed("emailAddress", "An e-mail needs an address.");
            case NotificationChannel.InApp or NotificationChannel.Email:
                break;
            default:
                return new DomainError.ValidationFailed("channel", "The channel is unknown.");
        }

        var notification = new Notification(Guid.CreateVersion7(now), delivery, trigger, content, now);
        if (notification.Channel == NotificationChannel.InApp)
        {
            notification.Deliver(now);
        }

        return notification;
    }

    /// <summary>Records that the provider accepted the e-mail: Pending → Sent.</summary>
    /// <param name="now">The current time.</param>
    /// <returns>The transition, or <see cref="DomainError.InvalidTransition"/> for anything but a pending e-mail.</returns>
    public Result<Transition<DeliveryStatus>> MarkSent(DateTimeOffset now)
    {
        if (Channel != NotificationChannel.Email || Status != DeliveryStatus.Pending)
        {
            return Refuse("MarkSent");
        }

        Deliver(now);
        return new Transition<DeliveryStatus>(DeliveryStatus.Pending, DeliveryStatus.Sent);
    }

    /// <summary>
    /// Records a failed attempt to send the e-mail. It stays Pending with the time of its next attempt, or becomes Failed
    /// when the schedule has no retry left.
    /// </summary>
    /// <param name="now">When the attempt failed.</param>
    /// <param name="schedule">The retry schedule.</param>
    /// <returns>The attempts and the retry time, or <see cref="DomainError.InvalidTransition"/> for anything but a pending e-mail.</returns>
    public Result<FailedAttempt> RecordFailedAttempt(DateTimeOffset now, EmailRetrySchedule schedule)
    {
        ArgumentNullException.ThrowIfNull(schedule);

        if (Channel != NotificationChannel.Email || Status != DeliveryStatus.Pending)
        {
            return Refuse("RecordFailedAttempt");
        }

        FailedAttempts++;
        LastFailedAt = now;
        var retryAt = schedule.NextAttemptAt(FailedAttempts, now);
        if (retryAt is null)
        {
            Status = DeliveryStatus.Failed;
        }

        return new FailedAttempt(FailedAttempts, retryAt);
    }

    /// <summary>Marks an in-app notification as read. Marking a read one again changes nothing.</summary>
    /// <param name="now">The current time.</param>
    /// <returns>What changed, or <see cref="DomainError.InvalidTransition"/> for an e-mail.</returns>
    public Result<ReadChange> MarkRead(DateTimeOffset now)
    {
        if (Channel != NotificationChannel.InApp)
        {
            return Refuse("MarkRead");
        }

        if (ReadAt is not null)
        {
            return ReadChange.AlreadyRead;
        }

        ReadAt = now;
        return ReadChange.MarkedRead;
    }

    private static DomainError.ValidationFailed? ValidateTrigger(NotificationTrigger trigger)
    {
        switch (trigger)
        {
            case AlertTrigger alert when !alert.Kind.IsAboutAlert():
                return new DomainError.ValidationFailed("kind", $"An alert cannot be notified as {alert.Kind}.");
            case AlertTrigger alert when alert.AlertId == Guid.Empty:
                return new DomainError.ValidationFailed("alertId", "The alert id must not be empty.");
            case AlertTrigger:
                break;
            case AppointmentMissedTrigger missed when missed.AppointmentId == Guid.Empty:
                return new DomainError.ValidationFailed("appointmentId", "The appointment id must not be empty.");
            case AppointmentMissedTrigger missed when !MissedAppointmentReasons.IsWellFormed(missed.ReasonCode):
                return new DomainError.ValidationFailed("reasonCode", "The reason must be a code such as no-show.");
            case AppointmentMissedTrigger:
                break;
            default:
                return new DomainError.ValidationFailed("kind", "The notification kind is unknown.");
        }

        return trigger.CaseId == Guid.Empty ? new DomainError.ValidationFailed("caseId", "The case id must not be empty.") : null;
    }

    private void Deliver(DateTimeOffset now)
    {
        Status = DeliveryStatus.Sent;
        SentAt = now;
        Raise(new NotificationDelivered(Id, now));
    }

    private DomainError.InvalidTransition Refuse(string action) =>
        new(nameof(Notification), Id, $"{Channel} {Status}", action);
}
