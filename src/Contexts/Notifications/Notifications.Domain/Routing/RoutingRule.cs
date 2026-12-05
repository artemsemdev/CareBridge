namespace Notifications.Domain.Routing;

/// <summary>
/// One routing rule: which events of a kind (an alert's by severity) go to which roles, on which channels. Rules are
/// configuration (<c>Notifications:Routing:Rules</c>), checked by <see cref="RoutingPolicy.Create"/> when the host starts.
/// </summary>
/// <param name="Kind">The kind of notification the rule applies to.</param>
/// <param name="Severities">
/// The alert severities it matches: at least one for an alert kind; none for a kind that is not about an alert (a missed
/// appointment has no severity), whose rule matches every event of the kind.
/// </param>
/// <param name="Roles">The roles whose members receive it (the realm roles, for example <c>CareCoordinator</c>); at least one.</param>
/// <param name="Channels">The channels it sends on; at least one.</param>
public sealed record RoutingRule(
    NotificationKind Kind,
    IReadOnlySet<Severity> Severities,
    IReadOnlySet<string> Roles,
    IReadOnlySet<NotificationChannel> Channels)
{
    /// <summary>Returns whether the rule applies to a trigger.</summary>
    /// <param name="trigger">The trigger.</param>
    /// <returns><see langword="true"/> for the rule's kind and, for an alert, one of its severities.</returns>
    public bool Matches(NotificationTrigger trigger)
    {
        ArgumentNullException.ThrowIfNull(trigger);
        return trigger.Kind == Kind && (trigger is not AlertTrigger alert || Severities.Contains(alert.Severity));
    }
}

/// <summary>
/// Someone who can receive notifications, with the roles that route them and, for e-mail, an address. v2 has no user
/// directory: the recipients are configuration (<c>Notifications:Recipients</c>), by default the demo personas of the
/// Keycloak realm with their synthetic addresses.
/// </summary>
/// <param name="UserKey">
/// The user's subject (<c>sub</c>) in the identity provider: the inbox of the signed-in user is the notifications whose
/// recipient is the subject of their token. An opaque key, never a name.
/// </param>
/// <param name="EmailAddress">The address e-mails go to, or <see langword="null"/> for in-app only.</param>
/// <param name="Roles">The user's roles; at least one.</param>
public sealed record Recipient(string UserKey, string? EmailAddress, IReadOnlySet<string> Roles);

/// <summary>One notification to send: a recipient on a channel.</summary>
/// <param name="RecipientKey">The recipient's user key (<see cref="Recipient.UserKey"/>).</param>
/// <param name="Channel">The channel.</param>
/// <param name="EmailAddress">The address, for <see cref="NotificationChannel.Email"/> only.</param>
public sealed record RoutedDelivery(string RecipientKey, NotificationChannel Channel, string? EmailAddress);
