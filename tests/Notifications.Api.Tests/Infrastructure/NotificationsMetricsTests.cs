using System.Diagnostics.Metrics;
using Microsoft.Extensions.DependencyInjection;
using Notifications.Api.Infrastructure.Telemetry;
using Notifications.Domain.Delivery;
using Notifications.Domain.Routing;

namespace Notifications.Api.Tests.Infrastructure;

/// <summary>The context's metrics: names, values and tags, with no PHI and no user in any tag.</summary>
public sealed class NotificationsMetricsTests
{
    private static readonly DateTimeOffset Now = new(2026, 12, 1, 8, 0, 0, TimeSpan.Zero);

    [Fact]
    public void Created_Delivered_AndFailedAttempts_AreCountedByTheirTags()
    {
        using var services = new ServiceCollection().AddMetrics().BuildServiceProvider();
        var metrics = new NotificationsMetrics(services.GetRequiredService<IMeterFactory>());
        var recorded = new List<(string Instrument, long Value, string Tags)>();
        using var listener = new MeterListener();
        listener.InstrumentPublished = (instrument, meterListener) =>
        {
            if (instrument.Meter.Name == NotificationsTelemetry.Name)
            {
                meterListener.EnableMeasurementEvents(instrument);
            }
        };
        listener.SetMeasurementEventCallback<long>((instrument, value, tags, _) =>
        {
            var pairs = new List<string>();
            foreach (var tag in tags)
            {
                pairs.Add($"{tag.Key}={tag.Value}");
            }

            recorded.Add((instrument.Name, value, string.Join(",", pairs.Order(StringComparer.Ordinal))));
        });
        listener.Start();

        metrics.Created([NewNotification(NotificationChannel.InApp), NewNotification(NotificationChannel.Email), NewNotification(NotificationChannel.InApp)]);
        metrics.Delivered(NotificationChannel.InApp, 2);
        metrics.Delivered(NotificationChannel.Email, 0);
        metrics.Delivered(NotificationChannel.Email);
        metrics.EmailAttemptFailed(EmailAttemptOutcome.Retried);
        metrics.EmailAttemptFailed(EmailAttemptOutcome.GaveUp);

        recorded.ShouldBe(
            [
                (NotificationsMetrics.NotificationsCreated, 2L, "carebridge.notification.channel=InApp,carebridge.notification.kind=AlertRaised"),
                (NotificationsMetrics.NotificationsCreated, 1L, "carebridge.notification.channel=Email,carebridge.notification.kind=AlertRaised"),
                (NotificationsMetrics.NotificationsDelivered, 2L, "carebridge.notification.channel=InApp"),
                (NotificationsMetrics.NotificationsDelivered, 1L, "carebridge.notification.channel=Email"),
                (NotificationsMetrics.EmailAttemptsFailed, 1L, "carebridge.delivery_attempt.outcome=Retried"),
                (NotificationsMetrics.EmailAttemptsFailed, 1L, "carebridge.delivery_attempt.outcome=GaveUp"),
            ],
            ignoreOrder: true);
        Should.Throw<ArgumentNullException>(() => metrics.Created(null!));
    }

    private static Notification NewNotification(NotificationChannel channel)
    {
        var trigger = new AlertTrigger(NotificationKind.AlertRaised, Guid.CreateVersion7(), Guid.CreateVersion7(), Severity.High, AlertType.Trend, null, Now);
        var content = NotificationContent.Create("Subject", "Body", "/alerts").Value.ShouldBeOfType<NotificationContent>();
        var address = channel == NotificationChannel.Email ? "cora@example.com" : null;
        return Notification.Create(new RoutedDelivery("synthetic-persona-cora", channel, address), trigger, content, Now)
            .Value.ShouldBeOfType<Notification>();
    }
}
