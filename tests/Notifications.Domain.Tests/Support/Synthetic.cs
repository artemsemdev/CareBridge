using Notifications.Domain.Common;
using Notifications.Domain.Delivery;
using Notifications.Domain.Routing;

namespace Notifications.Domain.Tests.Support;

/// <summary>Synthetic test data: the demo personas, the default routing of <c>appsettings.json</c>, alerts and missed appointments.</summary>
internal static class Synthetic
{
    public const string Cora = "synthetic-persona-cora";

    public const string DrLee = "synthetic-persona-dr-lee";

    public const string Omar = "synthetic-persona-omar";

    public const string Ava = "synthetic-persona-ava";

    public static readonly DateTimeOffset Now = new(2026, 12, 1, 8, 0, 0, TimeSpan.Zero);

    public static readonly IReadOnlyList<Recipient> Personas =
    [
        new(Cora, "cora@example.com", Set("CareCoordinator")),
        new(DrLee, "dr.lee@example.com", Set("Clinician")),
        new(Omar, "omar@example.com", Set("OpsManager")),
        new(Ava, "ava@example.com", Set("Auditor")),
    ];

    /// <summary>The default rules of <c>appsettings.json</c>.</summary>
    public static readonly IReadOnlyList<RoutingRule> DefaultRules =
    [
        new(NotificationKind.AlertRaised, Severities(Severity.Critical, Severity.High), Set("CareCoordinator"), Channels(NotificationChannel.InApp, NotificationChannel.Email)),
        new(NotificationKind.AlertRaised, Severities(Severity.Medium, Severity.Low), Set("CareCoordinator"), Channels(NotificationChannel.InApp)),
        new(NotificationKind.AlertEscalated, Severities(Enum.GetValues<Severity>()), Set("Clinician", "OpsManager"), Channels(NotificationChannel.InApp, NotificationChannel.Email)),
        new(NotificationKind.AppointmentMissed, Severities(), Set("CareCoordinator"), Channels(NotificationChannel.InApp)),
    ];

    public static RoutingPolicy DefaultPolicy() => RoutingPolicy.Create(DefaultRules, Personas).ShouldSucceed();

    public static AlertTrigger Raised(Severity severity, string? ruleCode = "threshold.oxygen-saturation") =>
        new(NotificationKind.AlertRaised, Guid.CreateVersion7(Now), Guid.CreateVersion7(Now), severity, AlertType.Threshold, ruleCode, Now);

    public static AlertTrigger Escalated() =>
        new(NotificationKind.AlertEscalated, Guid.CreateVersion7(Now), Guid.CreateVersion7(Now), Severity.Critical, AlertType.Threshold, "threshold.oxygen-saturation", Now.AddMinutes(15));

    public static AppointmentMissedTrigger Missed(string reasonCode = MissedAppointmentReasons.NoShow) =>
        new(Guid.CreateVersion7(Now), Guid.CreateVersion7(Now), AppointmentType.FollowUp, Now.AddMinutes(-20), reasonCode, Now);

    public static NotificationContent Content() =>
        NotificationContent.Create("[CareBridge] Critical alert", "Critical threshold alert raised.", "/alerts?caseId=1").ShouldSucceed();

    public static Notification InApp(NotificationTrigger? trigger = null) =>
        Notification.Create(new RoutedDelivery(Cora, NotificationChannel.InApp, null), trigger ?? Raised(Severity.Critical), Content(), Now).ShouldSucceed();

    public static Notification Email(NotificationTrigger? trigger = null) =>
        Notification.Create(new RoutedDelivery(Cora, NotificationChannel.Email, "cora@example.com"), trigger ?? Raised(Severity.Critical), Content(), Now).ShouldSucceed();

    public static EmailRetrySchedule Schedule(params int[] seconds) =>
        EmailRetrySchedule.Create(seconds.Select(value => TimeSpan.FromSeconds(value))).ShouldSucceed();

    public static IReadOnlySet<string> Set(params string[] values) => values.ToHashSet(StringComparer.Ordinal);

    public static IReadOnlySet<Severity> Severities(params Severity[] values) => values.ToHashSet();

    public static IReadOnlySet<NotificationChannel> Channels(params NotificationChannel[] values) => values.ToHashSet();
}

/// <summary>Assertions on <see cref="Result{T}"/>.</summary>
internal static class ResultAssertions
{
    public static T ShouldSucceed<T>(this Result<T> result)
        where T : notnull =>
        result.Value.ShouldBeOfType<T>($"Expected success but got {result.Value}.");

    public static DomainError.ValidationFailed ShouldFailOn<T>(this Result<T> result, string field)
        where T : notnull
    {
        var error = result.Value.ShouldBeOfType<DomainError.ValidationFailed>($"Expected a validation error on {field} but got {result.Value}.");
        error.Field.ShouldBe(field);
        return error;
    }
}
