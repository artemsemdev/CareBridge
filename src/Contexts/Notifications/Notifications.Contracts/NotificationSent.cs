using CareBridge.BuildingBlocks.Contracts;

namespace Notifications.Contracts;

/// <summary>
/// Published when a notification is delivered, in the same transaction as the change (transactional outbox): an in-app
/// notification when it is stored in the recipient's inbox, an e-mail when the provider (Mailpit's SMTP locally, Azure
/// Communication Services in Azure) accepted it. A notification is published once; an e-mail whose every attempt failed
/// is never published.
/// </summary>
/// <remarks>
/// <para>
/// PHI minimization (docs/architecture/event-contract-policy.md, section 4): the event says that a notification of a
/// template went to a user on a channel, not what it said and not where it went. The subject, body and e-mail address
/// stay in the context. The recipient is the user's key in the identity provider (the token's <c>sub</c>), not a GUID:
/// the Keycloak personas' subjects are strings (<c>synthetic-persona-cora</c>), so it is a key, never a name.
/// </para>
/// <para>
/// The live inbox (#81) subscribes to it: an <see cref="NotificationChannel.InApp"/> event tells the BFF's hub to push to
/// the user group of <see cref="RecipientUserKey"/>, and the SPA then reads the notification through the inbox API.
/// Audit records every delivery.
/// </para>
/// </remarks>
/// <param name="NotificationId">The notification.</param>
/// <param name="Channel">The channel it was delivered on.</param>
/// <param name="RecipientUserKey">The recipient: their subject in the identity provider.</param>
/// <param name="TemplateCode">The template it was rendered from, which names what it was about, for example <c>alert-raised</c>.</param>
/// <param name="SentAt">When it was delivered, in UTC.</param>
/// <param name="CaseId">The case of the alert or appointment it was about.</param>
/// <param name="AlertId">
/// The alert it was about: the source of the notification. Absent when it was about something else, a missed appointment
/// (<c>appointment-missed</c>).
/// </param>
[IntegrationEvent("carebridge.notifications.notification-sent", version: 1)]
public sealed record NotificationSent(
    Guid NotificationId,
    NotificationChannel Channel,
    string RecipientUserKey,
    string TemplateCode,
    DateTimeOffset SentAt,
    Guid? CaseId = null,
    Guid? AlertId = null) : IIntegrationEvent;
