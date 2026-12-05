using System.Net.Mail;
using Notifications.Domain.Common;

namespace Notifications.Domain.Routing;

/// <summary>
/// The routing rules and the recipients they resolve to: who gets which alert or missed appointment, on which channel.
/// Pure: it takes a trigger and returns the deliveries, with no I/O and no clock. The defaults are in the API's
/// <c>appsettings.json</c>:
/// <list type="bullet">
///   <item>a raised Critical or High alert: in-app and e-mail to the care coordinators;</item>
///   <item>a raised Medium or Low alert: in-app only to the care coordinators;</item>
///   <item>an escalated alert (a Critical alert nobody acknowledged within monitoring's SLA): in-app and e-mail to the
///   clinicians and the operations managers, the escalation recipients;</item>
///   <item>a missed appointment (a no-show, or not completed within its grace period): in-app only to the care
///   coordinators.</item>
/// </list>
/// </summary>
/// <remarks>
/// A recipient who is matched by several rules, or by one rule through several roles, gets one notification per channel:
/// <see cref="Route"/> returns each (recipient, channel) pair at most once, which the database's unique index
/// <c>ux_notifications_source_recipient_channel</c> then holds against a redelivered event.
/// </remarks>
public sealed class RoutingPolicy
{
    /// <summary>The longest recipient user key, the length of the <c>recipient_key</c> column.</summary>
    public const int MaxUserKeyLength = 200;

    /// <summary>The longest e-mail address (RFC 5321's path limit).</summary>
    public const int MaxEmailAddressLength = 254;

    private RoutingPolicy(IReadOnlyList<RoutingRule> rules, IReadOnlyList<Recipient> recipients)
    {
        Rules = rules;
        Recipients = recipients;
    }

    /// <summary>Gets the rules, in configuration order.</summary>
    public IReadOnlyList<RoutingRule> Rules { get; }

    /// <summary>Gets the recipients, in configuration order.</summary>
    public IReadOnlyList<Recipient> Recipients { get; }

    /// <summary>
    /// Creates a policy, or refuses one that would route nothing or route an e-mail to nobody: every rule needs a role and
    /// a channel, an alert rule a severity, and a rule of another kind no severity (it would never match one); every role a rule names needs a recipient; every recipient a key that no other
    /// recipient has and a role; an address must be a plain address; and a recipient whose role a rule e-mails needs an
    /// address.
    /// </summary>
    /// <param name="rules">The rules.</param>
    /// <param name="recipients">The recipients.</param>
    /// <returns>The policy, or a <see cref="DomainError.ValidationFailed"/> on <c>routing</c> that lists every problem.</returns>
    public static Result<RoutingPolicy> Create(IEnumerable<RoutingRule> rules, IEnumerable<Recipient> recipients)
    {
        ArgumentNullException.ThrowIfNull(rules);
        ArgumentNullException.ThrowIfNull(recipients);

        RoutingRule[] ruleList = [.. rules];
        Recipient[] recipientList = [.. recipients];
        var problems = Validate(ruleList, recipientList);
        if (problems.Count > 0)
        {
            return new DomainError.ValidationFailed("routing", string.Join(" ", problems));
        }

        return new RoutingPolicy(ruleList, recipientList);
    }

    /// <summary>
    /// Routes a trigger: every recipient who has a role of a rule that matches the trigger gets one delivery per channel
    /// of those rules. The result has each (recipient, channel) pair once, ordered by recipient key (ordinal) and then
    /// channel, so the same trigger always gives the same list. A trigger that no rule matches gives none.
    /// </summary>
    /// <param name="trigger">The trigger.</param>
    /// <returns>The deliveries.</returns>
    public IReadOnlyList<RoutedDelivery> Route(NotificationTrigger trigger)
    {
        ArgumentNullException.ThrowIfNull(trigger);

        var deliveries = new SortedDictionary<(string Key, NotificationChannel Channel), RoutedDelivery>(DeliveryOrder.Instance);
        foreach (var rule in Rules.Where(rule => rule.Matches(trigger)))
        {
            foreach (var recipient in Recipients.Where(recipient => recipient.Roles.Overlaps(rule.Roles)))
            {
                foreach (var channel in rule.Channels)
                {
                    var address = channel == NotificationChannel.Email ? recipient.EmailAddress : null;
                    deliveries.TryAdd((recipient.UserKey, channel), new RoutedDelivery(recipient.UserKey, channel, address));
                }
            }
        }

        return [.. deliveries.Values];
    }

    private static List<string> Validate(RoutingRule[] rules, Recipient[] recipients)
    {
        var problems = new List<string>();
        if (rules.Length == 0)
        {
            problems.Add("There is no routing rule.");
        }

        if (recipients.Length == 0)
        {
            problems.Add("There is no recipient.");
        }

        for (var index = 0; index < rules.Length; index++)
        {
            var rule = rules[index];
            if (!Enum.IsDefined(rule.Kind))
            {
                problems.Add($"Rule {index} has an unknown kind.");
            }

            if (Enum.IsDefined(rule.Kind) && !rule.Kind.IsAboutAlert())
            {
                if (rule.Severities.Count > 0)
                {
                    problems.Add($"Rule {index} is about {rule.Kind.TemplateCode()}, which has no severity: it takes no severities.");
                }
            }
            else if (rule.Severities.Count == 0 || rule.Severities.Any(severity => !Enum.IsDefined(severity)))
            {
                problems.Add($"Rule {index} needs at least one known severity.");
            }

            if (rule.Channels.Count == 0 || rule.Channels.Any(channel => !Enum.IsDefined(channel)))
            {
                problems.Add($"Rule {index} needs at least one known channel.");
            }

            if (rule.Roles.Count == 0 || rule.Roles.Any(string.IsNullOrWhiteSpace))
            {
                problems.Add($"Rule {index} needs at least one role, and no blank role.");
            }

            foreach (var role in rule.Roles.Where(role => !string.IsNullOrWhiteSpace(role) && !recipients.Any(recipient => recipient.Roles.Contains(role))))
            {
                problems.Add($"Rule {index} names the role {role}, which no recipient has.");
            }
        }

        var keys = new HashSet<string>(StringComparer.Ordinal);
        for (var index = 0; index < recipients.Length; index++)
        {
            var recipient = recipients[index];
            if (string.IsNullOrWhiteSpace(recipient.UserKey) || recipient.UserKey.Length > MaxUserKeyLength || recipient.UserKey.Trim() != recipient.UserKey)
            {
                problems.Add($"Recipient {index} needs a user key of 1 to {MaxUserKeyLength} characters without surrounding spaces.");
            }
            else if (!keys.Add(recipient.UserKey))
            {
                problems.Add($"Recipient {index} has the same user key as an earlier recipient.");
            }

            if (recipient.Roles.Count == 0 || recipient.Roles.Any(string.IsNullOrWhiteSpace))
            {
                problems.Add($"Recipient {index} needs at least one role, and no blank role.");
            }

            if (recipient.EmailAddress is { } address && !IsPlainAddress(address))
            {
                problems.Add($"Recipient {index} has an e-mail address that is not a plain address of at most {MaxEmailAddressLength} characters.");
            }

            var emailedBy = rules.Where(rule => rule.Channels.Contains(NotificationChannel.Email) && rule.Roles.Overlaps(recipient.Roles));
            if (recipient.EmailAddress is null && emailedBy.Any())
            {
                problems.Add($"Recipient {index} has a role that a rule sends e-mail to, but no e-mail address.");
            }
        }

        return problems;
    }

    /// <summary>A plain address: <c>local@domain</c>, no display name, no surrounding spaces.</summary>
    private static bool IsPlainAddress(string address) =>
        address.Length <= MaxEmailAddressLength
        && MailAddress.TryCreate(address, out var parsed)
        && string.Equals(parsed.Address, address, StringComparison.Ordinal)
        && parsed.DisplayName.Length == 0;

    private sealed class DeliveryOrder : IComparer<(string Key, NotificationChannel Channel)>
    {
        public static readonly DeliveryOrder Instance = new();

        public int Compare((string Key, NotificationChannel Channel) x, (string Key, NotificationChannel Channel) y)
        {
            var byKey = string.CompareOrdinal(x.Key, y.Key);
            return byKey != 0 ? byKey : x.Channel.CompareTo(y.Channel);
        }
    }
}
