using System.Text.Json;
using CareBridge.BuildingBlocks.Contracts;
using CareBridge.BuildingBlocks.Testing.Auth;
using CareBridge.BuildingBlocks.Testing.Categories;
using CareBridge.BuildingBlocks.Testing.Waiting;
using CareManagement.Contracts;
using Monitoring.Contracts;
using Monitoring.Integration.Tests.Infrastructure;

namespace Monitoring.Integration.Tests.Messaging;

/// <summary>
/// Care-management's <see cref="MilestoneMissed"/> put on its topic as care-management's host publishes it (#64, #65)
/// and consumed by monitoring through its own subscription and the durable inbox (#71): a missed milestone raises exactly
/// one High <c>missedMilestone</c> alert and <c>alert-raised</c> reaches the broker; the same message redelivered, copies
/// with new ids and copies delivered at once still store one alert and publish one event, without a dead letter; a body
/// written by hand from the committed JSON Schema is consumed (the consumer's side of the contract); an event without a
/// case is dead-lettered at once. Care-management's side, the scheduler publishing the event at an explicit instant, is
/// <c>CareManagement.Integration.Tests</c>' <c>IntegrationEventsTests.TheScheduler_DeliversMilestoneMissed_ExactlyOnce</c>. Every
/// identifier is synthetic.
/// </summary>
[Collection(MonitoringIntegrationTestGroup.Name)]
public sealed class MilestoneMissedConsumerTests(MonitoringIntegrationFixture fixture)
{
    private const string Call = "follow-up-call-48h";

    private static readonly TimeSpan Timeout = TimeSpan.FromSeconds(30);

    private static readonly TimeSpan QuietPeriod = TimeSpan.FromSeconds(3);

    private static CancellationToken CancellationToken => TestContext.Current.CancellationToken;

    [IntegrationFact]
    public async Task MilestoneMissed_OnTheWire_RaisesOneHighAlert_AndPublishesAlertRaised()
    {
        using var client = fixture.CreateClient(Personas.Cora);
        var missed = Missed();

        var messageId = await fixture.SendAsync(missed);

        var alert = await WaitForAlertAsync(client, missed.CaseId);
        var alertId = alert.GetProperty("id").GetGuid();
        alert.GetProperty("type").GetString().ShouldBe("missedMilestone");
        alert.GetProperty("severity").GetString().ShouldBe("high");
        alert.GetProperty("status").GetString().ShouldBe("open");
        alert.GetProperty("milestoneId").GetGuid().ShouldBe(missed.MilestoneId);
        alert.GetProperty("title").GetString().ShouldBe($"Missed care-plan milestone: {Call}");
        alert.GetProperty("description").GetString().ShouldNotBeNull().ShouldContain($"due on {missed.DueOn:yyyy-MM-dd}");

        var message = await fixture.ReadTapAsync(MonitoringIntegrationFixture.AlertRaisedTopic, alertId, Timeout);
        JsonSerializer.Deserialize<AlertRaised>(message.Body.ToString(), IntegrationEventJson.Options).ShouldBe(new AlertRaised(
            alertId,
            missed.CaseId,
            AlertType.MissedMilestone,
            AlertSeverity.High,
            alert.GetProperty("raisedAt").GetDateTimeOffset(),
            MilestoneId: missed.MilestoneId));
        message.Body.ToString().ShouldNotContain(Call, Case.Insensitive, "alert-raised carries no title or description");
        await WaitUntilHandledAsync(messageId);
        (await DeadLettersAsync(messageId)).ShouldBe(0);
    }

    [IntegrationFact]
    public async Task MilestoneMissed_Redelivered_Republished_AndDeliveredConcurrently_RaisesExactlyOneAlert()
    {
        using var client = fixture.CreateClient(Personas.Cora);
        var missed = Missed();
        var messageId = Guid.CreateVersion7();

        // The broker redelivers the same message (same id); care-management republishes it (new ids), several at once.
        await fixture.SendAsync(missed, messageId);
        await fixture.SendAsync(missed, messageId);
        Guid[] copies = await Task.WhenAll(Enumerable.Range(0, 4).Select(_ => fixture.SendAsync(missed)));
        await fixture.SendAsync(missed, messageId);

        await WaitUntilHandledAsync(messageId);
        foreach (var copy in copies)
        {
            await WaitUntilHandledAsync(copy);
        }

        (await CountAsync($"select count(*) from alerts where milestone_id = '{missed.MilestoneId}'")).ShouldBe(1);
        var alertId = (await WaitForAlertAsync(client, missed.CaseId)).GetProperty("id").GetGuid();
        (await fixture.CountTapAsync(MonitoringIntegrationFixture.AlertRaisedTopic, alertId, QuietPeriod)).ShouldBe(1, "one alert, one alert-raised");
        (await CountAsync($"select count(*) from wolverine.wolverine_incoming_envelopes where id = '{messageId}'"))
            .ShouldBe(1, "the inbox keeps one row per message id");
        foreach (var id in copies.Append(messageId))
        {
            (await DeadLettersAsync(id)).ShouldBe(0, "a lost race is retried, never dead-lettered");
        }
    }

    [IntegrationFact]
    public async Task MilestoneMissed_WrittenFromTheCommittedSchema_IsConsumed()
    {
        // contracts/events/carebridge.care-management.milestone-missed.v1.schema.json: six required properties, camelCase,
        // uuid strings, a date and a date-time. Written by hand, so the consumer reads the documented wire format and not
        // only what the shared record serializes to.
        using var client = fixture.CreateClient(Personas.Cora);
        var (milestoneId, carePlanId, caseId) = (Guid.CreateVersion7(), Guid.CreateVersion7(), Guid.CreateVersion7());
        var json = $$"""
            {
              "milestoneId": "{{milestoneId}}",
              "carePlanId": "{{carePlanId}}",
              "caseId": "{{caseId}}",
              "milestoneCode": "cardiology-follow-up",
              "dueOn": "2026-11-27",
              "missedAt": "2026-11-30T00:00:00.123456+00:00"
            }
            """;

        await fixture.SendJsonAsync<MilestoneMissed>(json);

        var alert = await WaitForAlertAsync(client, caseId);
        alert.GetProperty("milestoneId").GetGuid().ShouldBe(milestoneId);
        alert.GetProperty("title").GetString().ShouldBe("Missed care-plan milestone: cardiology-follow-up");
        alert.GetProperty("description").GetString().ShouldBe(
            "Milestone cardiology-follow-up was due on 2026-11-27 and was neither completed nor skipped within its grace period. "
            + "Care management marked it missed on 2026-11-30 at 00:00 UTC.");
    }

    [IntegrationFact]
    public async Task MilestoneMissed_WithoutACase_IsDeadLetteredAtOnce_AndRaisesNothing()
    {
        var missed = Missed() with { CaseId = Guid.Empty };

        var messageId = await fixture.SendAsync(missed);

        await Eventually.UntilAsync(
            async _ => await DeadLettersAsync(messageId) == 1,
            Timeout,
            "an event that breaks the producer's contract is dead-lettered",
            cancellationToken: CancellationToken);
        (await CountAsync($"select count(*) from alerts where milestone_id = '{missed.MilestoneId}'")).ShouldBe(0);
    }

    private static MilestoneMissed Missed()
    {
        var dueOn = DateOnly.FromDateTime(DateTime.UtcNow).AddDays(-3);
        return new MilestoneMissed(
            Guid.CreateVersion7(),
            Guid.CreateVersion7(),
            Guid.CreateVersion7(),
            Call,
            dueOn,
            new DateTimeOffset(dueOn.AddDays(3).ToDateTime(TimeOnly.MinValue), TimeSpan.Zero));
    }

    private static Task<JsonElement> WaitForAlertAsync(HttpClient client, Guid caseId) =>
        Eventually.ReturnsAsync(
            async _ =>
            {
                var page = JsonElement.Parse(await client.GetStringAsync($"/api/v1/alerts?caseId={caseId}", CancellationToken));
                return page.GetProperty("items").EnumerateArray().FirstOrDefault();
            },
            alert => alert.ValueKind == JsonValueKind.Object,
            Timeout,
            "the missed milestone raises an alert",
            cancellationToken: CancellationToken);

    private Task<long> CountAsync(string sql) => MonitoringIntegrationFixture.ScalarAsync(fixture.Database, sql);

    private Task<long> DeadLettersAsync(Guid messageId) =>
        CountAsync($"select count(*) from wolverine.wolverine_dead_letters where id = '{messageId}'");

    /// <summary>Waits until the inbox has marked the message handled, so a "nothing more happened" check is not premature.</summary>
    private Task WaitUntilHandledAsync(Guid messageId) =>
        Eventually.UntilAsync(
            async _ => await CountAsync(
                $"select count(*) from wolverine.wolverine_incoming_envelopes where id = '{messageId}' and status = 'Handled'") == 1,
            Timeout,
            $"message {messageId} is handled",
            cancellationToken: CancellationToken);
}
