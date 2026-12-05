using System.Net.Http.Json;
using System.Text.Json;
using CareBridge.BuildingBlocks.Contracts;
using CareBridge.BuildingBlocks.Messaging.Outbox;
using CareBridge.BuildingBlocks.Testing.Auth;
using CareBridge.BuildingBlocks.Testing.Categories;
using CareBridge.BuildingBlocks.Testing.Waiting;
using Monitoring.Contracts;
using Notifications.Contracts;
using Notifications.Integration.Tests.Infrastructure;

namespace Notifications.Integration.Tests.Messaging;

/// <summary>
/// The demo path end to end, against real infrastructure: monitoring's <c>alert-raised</c> on the Service Bus emulator,
/// the notifications subscription, the inbox in PostgreSQL, e-mail over SMTP to Mailpit (read through its HTTP API), and
/// <c>notification-sent</c> on its topic.
/// </summary>
[Collection(NotificationsIntegrationTestGroup.Name)]
public sealed class AlertNotificationTests(NotificationsIntegrationFixture fixture, ITestOutputHelper output)
{
    private static readonly TimeSpan Timeout = TimeSpan.FromSeconds(60);

    private static readonly TimeSpan QuietPeriod = TimeSpan.FromSeconds(3);

    private static CancellationToken CancellationToken => TestContext.Current.CancellationToken;

    [IntegrationFact]
    public async Task CriticalAlertRaised_OnTheWire_SendsCoraAnEmailInMailpit_AndAnInAppNotification()
    {
        using var cora = fixture.CreateClient(Personas.Cora);
        var raised = Raised(AlertSeverity.Critical);

        var messageId = await fixture.SendAsync(raised);

        var mail = (await WaitForMailAsync(raised.CaseId, 1)).ShouldHaveSingleItem();
        mail.GetProperty("Subject").GetString().ShouldBe($"[CareBridge] Critical alert on case {raised.CaseId}");
        mail.GetProperty("To").EnumerateArray().Select(to => to.GetProperty("Address").GetString()).ShouldBe(["cora@example.com"]);
        mail.GetProperty("From").GetProperty("Address").GetString().ShouldBe("carebridge-notifications@example.com");
        var message = await fixture.ReadMailpitMessageAsync(mail.GetProperty("ID").GetString()!);
        var text = message.GetProperty("Text").GetString().ShouldNotBeNull();
        text.ShouldContain($"Case: {raised.CaseId}");
        text.ShouldContain($"Alert: {raised.AlertId}");
        text.ShouldContain($"https://localhost:7100/alerts?caseId={raised.CaseId}");
        text.ShouldContain("This message carries no clinical details.");
        var headers = await fixture.ReadMailpitHeadersAsync(mail.GetProperty("ID").GetString()!);
        var notificationId = Guid.Parse(headers.GetProperty("X-Carebridge-Notification-Id")[0].GetString()!);

        var inApp = (await WaitForInboxAsync(cora, raised.CaseId)).ShouldHaveSingleItem();
        inApp.GetProperty("kind").GetString().ShouldBe("alertRaised");
        inApp.GetProperty("severity").GetString().ShouldBe("critical");
        inApp.GetProperty("link").GetString().ShouldBe($"/alerts?caseId={raised.CaseId}");

        var sent = await fixture.ReadTapAsync(NotificationsIntegrationFixture.NotificationSentTopic, notificationId, Timeout);
        sent.Subject.ShouldBe("carebridge.notifications.notification-sent.v1");
        sent.ApplicationProperties[CloudEventProperties.DataVersion].ShouldBe("1");
        var body = JsonSerializer.Deserialize<NotificationSent>(sent.Body.ToString(), IntegrationEventJson.Options).ShouldNotBeNull();
        body.Channel.ShouldBe(NotificationChannel.Email);
        body.RecipientUserKey.ShouldBe(Personas.Cora.Subject);
        body.TemplateCode.ShouldBe("alert-raised");
        body.CaseId.ShouldBe(raised.CaseId);
        body.AlertId.ShouldBe(raised.AlertId);
        sent.Body.ToString().ShouldNotContain("example.com", Case.Insensitive, "notification-sent carries no e-mail address");
        await WaitUntilHandledAsync(messageId);
        output.WriteLine($"Alert {raised.AlertId}: e-mail {notificationId} in Mailpit, in-app {inApp.GetProperty("id")}, notification-sent on the wire.");
    }

    [IntegrationFact]
    public async Task AlertRaised_Redelivered_AndRepublished_SendsExactlyOneEmail()
    {
        using var cora = fixture.CreateClient(Personas.Cora);
        var raised = Raised(AlertSeverity.High);
        var messageId = Guid.CreateVersion7();

        // The broker redelivers the same message (same id); monitoring republishes it (new ids), some at once.
        await fixture.SendAsync(raised, messageId);
        await fixture.SendAsync(raised, messageId);
        Guid[] copies = await Task.WhenAll(Enumerable.Range(0, 3).Select(_ => fixture.SendAsync(raised)));

        await WaitUntilHandledAsync(messageId);
        foreach (var copy in copies)
        {
            await WaitUntilHandledAsync(copy);
        }

        await WaitForMailAsync(raised.CaseId, 1);
        await Task.Delay(QuietPeriod, CancellationToken);
        (await fixture.SearchMailpitAsync(raised.CaseId.ToString())).Count.ShouldBe(1, "one e-mail however often the event arrives");
        (await WaitForInboxAsync(cora, raised.CaseId)).Count.ShouldBe(1);
        (await CountAsync($"select count(*) from notifications where source_id = '{raised.AlertId}'")).ShouldBe(2, "one in-app and one e-mail row");
        (await CountAsync($"select count(*) from wolverine.wolverine_dead_letters where id in ('{messageId}', '{string.Join("', '", copies)}')"))
            .ShouldBe(0, "a duplicate or a lost race is never dead-lettered");
    }

    [IntegrationFact]
    public async Task MediumAlertRaised_OnTheWire_GivesAnInAppNotification_AndNoEmail()
    {
        using var cora = fixture.CreateClient(Personas.Cora);
        var raised = Raised(AlertSeverity.Medium);

        var messageId = await fixture.SendAsync(raised);

        await WaitUntilHandledAsync(messageId);
        var inApp = (await WaitForInboxAsync(cora, raised.CaseId)).ShouldHaveSingleItem();
        var id = inApp.GetProperty("id").GetGuid();
        (await fixture.ReadTapAsync(NotificationsIntegrationFixture.NotificationSentTopic, id, Timeout)).Body.ToString().ShouldContain("\"InApp\"", Case.Sensitive);
        await Task.Delay(QuietPeriod, CancellationToken);
        (await fixture.SearchMailpitAsync(raised.CaseId.ToString())).ShouldBeEmpty();
    }

    [IntegrationFact]
    public async Task AlertEscalated_OnTheWire_EmailsTheClinicianAndTheOpsManager()
    {
        var raisedAt = DateTimeOffset.UtcNow.AddMinutes(-15);
        var escalated = new AlertEscalated(Guid.CreateVersion7(), Guid.CreateVersion7(), AlertType.Trend, AlertSeverity.Critical, raisedAt, raisedAt.AddMinutes(15), "trend.weight-gain");

        await fixture.SendAsync(escalated);

        var mails = await WaitForMailAsync(escalated.CaseId, 2);
        mails.Select(mail => mail.GetProperty("To")[0].GetProperty("Address").GetString()).Order(StringComparer.Ordinal)
            .ShouldBe(["dr.lee@example.com", "omar@example.com"]);
        mails.ShouldAllBe(mail => mail.GetProperty("Subject").GetString()!.StartsWith("[CareBridge] Escalated:", StringComparison.Ordinal));
    }

    private static AlertRaised Raised(AlertSeverity severity) =>
        new(Guid.CreateVersion7(), Guid.CreateVersion7(), AlertType.Threshold, severity, DateTimeOffset.UtcNow, RuleCode: "threshold.oxygen-saturation");

    private Task<IReadOnlyList<JsonElement>> WaitForMailAsync(Guid caseId, int count) =>
        Eventually.ReturnsAsync(
            _ => fixture.SearchMailpitAsync(caseId.ToString()),
            mails => mails.Count >= count,
            Timeout,
            $"Mailpit should hold {count} e-mail(s) of the case",
            cancellationToken: CancellationToken);

    private static Task<IReadOnlyList<JsonElement>> WaitForInboxAsync(HttpClient client, Guid caseId) =>
        Eventually.ReturnsAsync<IReadOnlyList<JsonElement>>(
            async token =>
            {
                var page = await client.GetFromJsonAsync<JsonElement>("/api/v1/notifications?pageSize=100", token);
                return [.. page.GetProperty("items").EnumerateArray().Where(item => item.GetProperty("caseId").GetGuid() == caseId)];
            },
            items => items.Count > 0,
            Timeout,
            "the inbox should show the case's notification",
            cancellationToken: CancellationToken);

    private Task<long> CountAsync(string sql) => NotificationsIntegrationFixture.ScalarAsync(fixture.Database, sql);

    private Task WaitUntilHandledAsync(Guid messageId) =>
        Eventually.UntilAsync(
            async _ => await CountAsync(
                $"select count(*) from wolverine.wolverine_incoming_envelopes where id = '{messageId}' and status = 'Handled'") == 1,
            Timeout,
            $"message {messageId} is handled",
            cancellationToken: CancellationToken);
}
