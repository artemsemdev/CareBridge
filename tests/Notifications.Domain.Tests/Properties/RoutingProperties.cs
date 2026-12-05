using CsCheck;
using Notifications.Domain.Delivery;
using Notifications.Domain.Routing;
using Notifications.Domain.Tests.Support;
using static Notifications.Domain.Tests.Support.Synthetic;

namespace Notifications.Domain.Tests.Properties;

/// <summary>Properties of routing and delivery over generated rules, recipients, alerts and attempt sequences (CsCheck).</summary>
public sealed class RoutingProperties
{
    private static readonly string[] Roles = ["CareCoordinator", "Clinician", "OpsManager", "Auditor"];

    // A rule of a kind that is not about an alert (a missed appointment) takes no severities.
    private static readonly Gen<RoutingRule> Rule =
        Gen.Select(
            Gen.Enum<NotificationKind>(),
            Gen.Enum<Severity>().Array[1, 4],
            Gen.Int[0, 3].Select(index => Roles[index]).Array[1, 3],
            Gen.Enum<NotificationChannel>().Array[1, 2],
            (kind, severities, roles, channels) => new RoutingRule(
                kind,
                kind.IsAboutAlert() ? severities.ToHashSet() : new HashSet<Severity>(),
                roles.ToHashSet(StringComparer.Ordinal),
                channels.ToHashSet()));

    private static readonly Gen<NotificationTrigger> Trigger =
        Gen.Select(
            Gen.Enum<NotificationKind>(),
            Gen.Enum<Severity>(),
            Gen.Enum<AlertType>(),
            Gen.Enum<AppointmentType>(),
            (kind, severity, type, appointmentType) => kind.IsAboutAlert()
                ? new AlertTrigger(kind, Guid.CreateVersion7(Now), Guid.CreateVersion7(Now), severity, type, null, Now)
                : (NotificationTrigger)new AppointmentMissedTrigger(Guid.CreateVersion7(Now), Guid.CreateVersion7(Now), appointmentType, Now.AddHours(-5), MissedAppointmentReasons.NotCompleted, Now));

    [Fact]
    public void Route_DeliversOnlyWhatAMatchingRuleAsks_OncePerRecipientAndChannel_WithAnAddressForEmail() =>
        Gen.Select(Rule.Array[1, 5], Trigger).Sample((rules, trigger) =>
        {
            var policy = RoutingPolicy.Create(rules, Personas).ShouldSucceed();

            var deliveries = policy.Route(trigger);

            deliveries.Select(delivery => (delivery.RecipientKey, delivery.Channel)).ShouldBeUnique();
            foreach (var delivery in deliveries)
            {
                var recipient = Personas.Single(candidate => candidate.UserKey == delivery.RecipientKey);
                rules.ShouldContain(rule => rule.Matches(trigger) && rule.Channels.Contains(delivery.Channel) && rule.Roles.Overlaps(recipient.Roles));
                delivery.EmailAddress.ShouldBe(delivery.Channel == NotificationChannel.Email ? recipient.EmailAddress : null);
            }

            // Completeness: every recipient a matching rule names gets each of the rule's channels.
            foreach (var rule in rules.Where(rule => rule.Matches(trigger)))
            {
                foreach (var recipient in Personas.Where(recipient => recipient.Roles.Overlaps(rule.Roles)))
                {
                    foreach (var channel in rule.Channels)
                    {
                        deliveries.ShouldContain(new RoutedDelivery(recipient.UserKey, channel, channel == NotificationChannel.Email ? recipient.EmailAddress : null));
                    }
                }
            }
        });

    [Fact]
    public void EmailAttempts_NeverExceedTheSchedule_AndEndSentOrFailed() =>
        Gen.Select(Gen.Int[1, 1_000].Array[0, EmailRetrySchedule.MaxRetries], Gen.Bool.Array[1, 15]).Sample((delays, outcomes) =>
        {
            var schedule = Schedule(delays);
            var notification = Email();
            var now = Now;
            var attempts = 0;

            foreach (var accepted in outcomes)
            {
                if (notification.Status != DeliveryStatus.Pending)
                {
                    break;
                }

                attempts++;
                if (accepted)
                {
                    notification.MarkSent(now).ShouldSucceed();
                    break;
                }

                var failed = notification.RecordFailedAttempt(now, schedule).ShouldSucceed();
                failed.Attempts.ShouldBe(attempts);
                now = failed.RetryAt ?? now;
            }

            attempts.ShouldBeLessThanOrEqualTo(schedule.MaxAttempts);
            notification.FailedAttempts.ShouldBeLessThan(schedule.MaxAttempts + 1);
            if (notification.Status == DeliveryStatus.Failed)
            {
                notification.FailedAttempts.ShouldBe(schedule.MaxAttempts);
            }
        });
}
