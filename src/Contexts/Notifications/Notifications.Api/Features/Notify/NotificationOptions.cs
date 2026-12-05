using Notifications.Domain.Common;
using Notifications.Domain.Routing;

namespace Notifications.Api.Features.Notify;

/// <summary>
/// The routing settings, bound from <c>Notifications:Routing</c>: the rules (<c>Rules</c>) and the recipient directory
/// (<c>Recipients</c>). <c>appsettings.json</c> holds the documented defaults, and the host checks
/// them at start-up through <see cref="RoutingPolicy.Create"/>: a broken rule or recipient stops it with every problem.
/// </summary>
/// <remarks>
/// <para>
/// <b>Recipients.</b> v2 has no user directory (Keycloak and Entra hold the users, and no context mirrors them). The
/// recipients are therefore configuration: each has the user key the identity provider puts in a token's <c>sub</c> (the
/// inbox shows a caller the notifications whose recipient key is their <c>sub</c>), an e-mail address, and the
/// application roles the rules address. The defaults are the four synthetic demo personas of
/// <c>infra/keycloak/carebridge-realm.json</c> (Cora, Dr. Lee, Omar, Ava) with their <c>@example.com</c> addresses. A
/// deployment replaces them, for example in Azure with the Entra object ids:
/// <c>Notifications__Routing__Recipients__0__UserKey=&lt;object id&gt;</c>.
/// </para>
/// <para>
/// <b>Rules.</b> A rule matches an alert event by kind and severity (a missed appointment, which has no severity, by
/// kind only), and sends it on its channels to every recipient with one of its roles. The defaults: an alert raised at
/// Critical or High goes to the care coordinators in the inbox and by e-mail, at Medium or Low in the inbox only; an
/// escalated alert (Critical, nobody acknowledged it within the SLA) goes to the clinicians and the operations managers in
/// the inbox and by e-mail, because the coordinators have had it in their inbox and their e-mail since it was raised; a
/// missed appointment goes to the care coordinators in the inbox, so they can follow up and rebook.
/// </para>
/// </remarks>
public sealed class NotificationRoutingOptions
{
    /// <summary>The configuration section.</summary>
    public const string SectionName = "Notifications:Routing";

    /// <summary>Gets the routing rules.</summary>
    public IList<RoutingRuleOptions> Rules { get; } = [];

    /// <summary>Gets the recipients: the configured directory.</summary>
    public IList<RecipientOptions> Recipients { get; } = [];

    /// <summary>Builds the routing policy, or the validation error that lists every problem.</summary>
    /// <returns>The policy.</returns>
    public Result<RoutingPolicy> ToPolicy() => RoutingPolicy.Create(
        Rules.Select(rule => new RoutingRule(
            rule.Kind,
            rule.Severities.ToHashSet(),
            rule.Roles.ToHashSet(StringComparer.Ordinal),
            rule.Channels.ToHashSet())),
        Recipients.Select(recipient => new Recipient(
            recipient.UserKey ?? string.Empty,
            string.IsNullOrWhiteSpace(recipient.EmailAddress) ? null : recipient.EmailAddress,
            recipient.Roles.ToHashSet(StringComparer.Ordinal))));
}

/// <summary>One routing rule: the events it matches, and to whom and on which channels it sends them.</summary>
public sealed class RoutingRuleOptions
{
    /// <summary>Gets or sets the kind of event: <c>AlertRaised</c>, <c>AlertEscalated</c> or <c>AppointmentMissed</c>.</summary>
    public NotificationKind Kind { get; set; }

    /// <summary>Gets the severities the rule matches: at least one for an alert kind, none for <c>AppointmentMissed</c>.</summary>
    public IList<Severity> Severities { get; } = [];

    /// <summary>Gets the application roles of the recipients (for example <c>CareCoordinator</c>).</summary>
    public IList<string> Roles { get; } = [];

    /// <summary>Gets the channels: <c>InApp</c> and <c>Email</c>.</summary>
    public IList<NotificationChannel> Channels { get; } = [];
}

/// <summary>One recipient of the configured directory.</summary>
public sealed class RecipientOptions
{
    /// <summary>Gets or sets the user key: the <c>sub</c> of the user's tokens.</summary>
    public string? UserKey { get; set; }

    /// <summary>Gets or sets the e-mail address; required when a rule sends e-mail to one of the roles.</summary>
    public string? EmailAddress { get; set; }

    /// <summary>Gets the application roles, as in the identity provider.</summary>
    public IList<string> Roles { get; } = [];
}

/// <summary>The links in notifications, bound from <c>Notifications:Links</c>.</summary>
public sealed class NotificationLinkOptions
{
    /// <summary>The configuration section.</summary>
    public const string SectionName = "Notifications:Links";

    /// <summary>
    /// Gets or sets the SPA's public address, the base of the absolute link in an e-mail (the in-app notification keeps the
    /// relative link). The AppHost passes the BFF's URL, which serves the SPA.
    /// </summary>
    public Uri? SpaBaseUrl { get; set; }

    /// <summary>Whether the settings are valid: an absolute http or https URL.</summary>
    /// <returns><see langword="true"/> when valid.</returns>
    public bool IsValid() => SpaBaseUrl is { IsAbsoluteUri: true } url && (url.Scheme == Uri.UriSchemeHttps || url.Scheme == Uri.UriSchemeHttp);
}
