using System.Net.Http.Json;
using System.Text.Json;
using CareBridge.BuildingBlocks.Contracts;
using CareBridge.BuildingBlocks.Testing.Auth;
using CareBridge.BuildingBlocks.Testing.Categories;
using CareBridge.BuildingBlocks.Testing.Waiting;
using Coordination.Contracts;
using Notifications.Contracts;
using Notifications.Integration.Tests.Infrastructure;

namespace Notifications.Integration.Tests.Messaging;

/// <summary>
/// A missed appointment end to end, against real infrastructure (#269): coordination's <c>appointment-missed</c> on the
/// Service Bus emulator, the notifications subscription, the coordinator's inbox in PostgreSQL, and
/// <c>notification-sent</c> on its topic; no e-mail reaches Mailpit. The same event redelivered and republished leaves one
/// notification without a dead letter; a body written by hand from the committed JSON Schema is consumed (the consumer's
/// side of the contract); an event that breaks the contract is dead-lettered at once. Every identifier is synthetic.
/// </summary>
[Collection(NotificationsIntegrationTestGroup.Name)]
public sealed class AppointmentNotificationTests(NotificationsIntegrationFixture fixture)
{
    private static readonly TimeSpan Timeout = TimeSpan.FromSeconds(60);

    private static readonly TimeSpan QuietPeriod = TimeSpan.FromSeconds(3);

    private static CancellationToken CancellationToken => TestContext.Current.CancellationToken;

    [IntegrationFact]
    public async Task AppointmentMissed_OnTheWire_GivesCoraOneInAppNotification_AndPublishesNotificationSent_WithoutEmail()
    {
        using var cora = fixture.CreateClient(Personas.Cora);
        var missed = Missed();

        var messageId = await fixture.SendAsync(missed);

        var inApp = (await WaitForInboxAsync(cora, missed.CaseId)).ShouldHaveSingleItem();
        inApp.GetProperty("kind").GetString().ShouldBe("appointmentMissed");
        inApp.GetProperty("appointmentId").GetGuid().ShouldBe(missed.AppointmentId);
        inApp.GetProperty("alertId").ValueKind.ShouldBe(JsonValueKind.Null);
        inApp.GetProperty("severity").ValueKind.ShouldBe(JsonValueKind.Null);
        inApp.GetProperty("subject").GetString().ShouldBe($"[CareBridge] Missed follow-up visit on case {missed.CaseId}");
        inApp.GetProperty("link").GetString().ShouldBe($"/cases/{missed.CaseId}?tab=appointments");
        var notificationId = inApp.GetProperty("id").GetGuid();

        var sent = await fixture.ReadTapAsync(NotificationsIntegrationFixture.NotificationSentTopic, notificationId, Timeout);
        sent.Subject.ShouldBe("carebridge.notifications.notification-sent.v1");
        var body = JsonSerializer.Deserialize<NotificationSent>(sent.Body.ToString(), IntegrationEventJson.Options).ShouldNotBeNull();
        body.Channel.ShouldBe(NotificationChannel.InApp);
        body.RecipientUserKey.ShouldBe(Personas.Cora.Subject);
        body.TemplateCode.ShouldBe("appointment-missed");
        body.CaseId.ShouldBe(missed.CaseId);
        body.AlertId.ShouldBeNull();

        await WaitUntilHandledAsync(messageId);
        await Task.Delay(QuietPeriod, CancellationToken);
        (await fixture.SearchMailpitAsync(missed.CaseId.ToString())).ShouldBeEmpty();
    }

    [IntegrationFact]
    public async Task AppointmentMissed_Redelivered_AndRepublished_LeavesExactlyOneNotification()
    {
        using var cora = fixture.CreateClient(Personas.Cora);
        var missed = Missed();
        var messageId = Guid.CreateVersion7();

        // The broker redelivers the same message (same id); a copy arrives with new ids, some at once.
        await fixture.SendAsync(missed, messageId);
        await fixture.SendAsync(missed, messageId);
        Guid[] copies = await Task.WhenAll(Enumerable.Range(0, 3).Select(_ => fixture.SendAsync(missed)));

        await WaitUntilHandledAsync(messageId);
        foreach (var copy in copies)
        {
            await WaitUntilHandledAsync(copy);
        }

        (await WaitForInboxAsync(cora, missed.CaseId)).Count.ShouldBe(1);
        (await CountAsync($"select count(*) from notifications where source_id = '{missed.AppointmentId}'")).ShouldBe(1, "one in-app row");
        (await fixture.CountTapAsync(NotificationsIntegrationFixture.NotificationSentTopic, missed.CaseId, QuietPeriod)).ShouldBe(1);
        (await CountAsync($"select count(*) from wolverine.wolverine_dead_letters where id in ('{messageId}', '{string.Join("', '", copies)}')"))
            .ShouldBe(0, "a duplicate or a lost race is never dead-lettered");
    }

    [IntegrationFact]
    public async Task AppointmentMissed_WrittenFromTheCommittedSchema_IsConsumed()
    {
        // contracts/events/carebridge.coordination.appointment-missed.v1.schema.json: six required properties, camelCase,
        // uuid strings, a PascalCase enum name, date-times and the reason code; milestoneId optional. Written by hand, so
        // the consumer reads the documented wire format and not only what the shared record serializes to.
        using var cora = fixture.CreateClient(Personas.Cora);
        var (appointmentId, caseId) = (Guid.CreateVersion7(), Guid.CreateVersion7());
        var json = $$"""
            {
              "appointmentId": "{{appointmentId}}",
              "caseId": "{{caseId}}",
              "appointmentType": "LabWork",
              "scheduledAt": "2026-11-30T09:00:00+00:00",
              "missedAt": "2026-11-30T13:00:00.123456+00:00",
              "reasonCode": "not-completed",
              "milestoneId": null
            }
            """;

        await fixture.SendJsonAsync<AppointmentMissed>(json);

        var inApp = (await WaitForInboxAsync(cora, caseId)).ShouldHaveSingleItem();
        inApp.GetProperty("appointmentId").GetGuid().ShouldBe(appointmentId);
        inApp.GetProperty("subject").GetString().ShouldBe($"[CareBridge] Missed lab work appointment on case {caseId}");
        inApp.GetProperty("body").GetString().ShouldBe(
            $"Lab work appointment scheduled for 2026-11-30 09:00 UTC missed for case {caseId}: not completed within its grace period. "
            + "Open the appointments of the case to follow up.");
    }

    [IntegrationFact]
    public async Task AppointmentMissed_WithAnEmptyCaseId_IsDeadLetteredAtOnce_AndCreatesNothing()
    {
        var missed = Missed() with { CaseId = Guid.Empty };

        var messageId = await fixture.SendAsync(missed);

        await Eventually.UntilAsync(
            async _ => await CountAsync($"select count(*) from wolverine.wolverine_dead_letters where id = '{messageId}'") == 1,
            Timeout,
            "an event that breaks the producer's contract is dead-lettered",
            cancellationToken: CancellationToken);
        (await CountAsync($"select count(*) from notifications where source_id = '{missed.AppointmentId}'")).ShouldBe(0);
    }

    private static AppointmentMissed Missed()
    {
        var scheduledAt = new DateTimeOffset(2026, 11, 30, 14, 0, 0, TimeSpan.Zero);
        return new(Guid.CreateVersion7(), Guid.CreateVersion7(), AppointmentType.FollowUp, scheduledAt, scheduledAt.AddMinutes(20), "no-show");
    }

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
