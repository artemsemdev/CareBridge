using System.Text.Json;
using CareBridge.BuildingBlocks.Contracts;
using CareBridge.BuildingBlocks.Testing.Auth;
using CareBridge.BuildingBlocks.Testing.Categories;
using CareBridge.BuildingBlocks.Testing.Waiting;
using Coordination.Contracts;
using Coordination.Integration.Tests.Infrastructure;
using Monitoring.Contracts;

namespace Coordination.Integration.Tests.Messaging;

/// <summary>
/// Monitoring's <see cref="AlertRaised"/> put on its topic as monitoring's host publishes it (#70, #71) and consumed by
/// coordination through its own subscription and the durable inbox (#77): an alert creates exactly one task, due its SLA
/// after the alert was raised, and <c>task-created</c> reaches the broker; the same message redelivered, copies with new
/// ids and copies delivered at once still store one task and publish one event, without a dead letter; a body written
/// by hand from the committed JSON Schema is consumed (the consumer's side of the contract); an event that breaks the
/// contract is dead-lettered at once. Every identifier is synthetic.
/// </summary>
[Collection(CoordinationIntegrationTestGroup.Name)]
public sealed class AlertRaisedConsumerTests(CoordinationIntegrationFixture fixture)
{
    private static readonly TimeSpan Timeout = TimeSpan.FromSeconds(30);

    private static readonly TimeSpan QuietPeriod = TimeSpan.FromSeconds(3);

    private static CancellationToken CancellationToken => TestContext.Current.CancellationToken;

    [IntegrationFact]
    public async Task AlertRaised_OnTheWire_CreatesOneTask_AndPublishesTaskCreated()
    {
        using var client = fixture.CreateClient(Personas.Cora);
        var alert = Raised(AlertSeverity.Critical);

        var messageId = await fixture.SendAsync(alert);

        var task = await WaitForTaskAsync(client, alert.CaseId);
        var taskId = task.GetProperty("id").GetGuid();
        task.GetProperty("alertId").GetGuid().ShouldBe(alert.AlertId);
        task.GetProperty("type").GetString().ShouldBe("alertFollowUp");
        task.GetProperty("priority").GetString().ShouldBe("urgent");
        task.GetProperty("status").GetString().ShouldBe("open");
        task.GetProperty("dueAt").GetDateTimeOffset().ShouldBe(alert.RaisedAt.AddHours(1), "the Urgent SLA from the alert");

        var message = await fixture.ReadTapAsync(CoordinationIntegrationFixture.TaskCreatedTopic, taskId, Timeout);
        message.Subject.ShouldBe("carebridge.coordination.task-created.v1");
        JsonSerializer.Deserialize<TaskCreated>(message.Body.ToString(), IntegrationEventJson.Options).ShouldBe(new TaskCreated(
            taskId,
            alert.CaseId,
            "alert-follow-up",
            TaskPriority.Urgent,
            alert.RaisedAt.AddHours(1),
            task.GetProperty("openedAt").GetDateTimeOffset(),
            alert.AlertId));
        message.Body.ToString().ShouldNotContain("title", Case.Insensitive, "task-created carries no free text");
        await WaitUntilHandledAsync(messageId);
        (await DeadLettersAsync(messageId)).ShouldBe(0);
    }

    [IntegrationFact]
    public async Task AlertRaised_Redelivered_Republished_AndDeliveredConcurrently_CreatesExactlyOneTask()
    {
        using var client = fixture.CreateClient(Personas.Cora);
        var alert = Raised(AlertSeverity.High);
        var messageId = Guid.CreateVersion7();

        // The broker redelivers the same message (same id); monitoring republishes it (new ids), several at once.
        await fixture.SendAsync(alert, messageId);
        await fixture.SendAsync(alert, messageId);
        Guid[] copies = await Task.WhenAll(Enumerable.Range(0, 4).Select(_ => fixture.SendAsync(alert)));
        await fixture.SendAsync(alert, messageId);

        await WaitUntilHandledAsync(messageId);
        foreach (var copy in copies)
        {
            await WaitUntilHandledAsync(copy);
        }

        (await CountAsync($"select count(*) from care_tasks where alert_id = '{alert.AlertId}'")).ShouldBe(1);
        var taskId = (await WaitForTaskAsync(client, alert.CaseId)).GetProperty("id").GetGuid();
        (await fixture.CountTapAsync(CoordinationIntegrationFixture.TaskCreatedTopic, taskId, QuietPeriod)).ShouldBe(1, "one task, one task-created");
        (await CountAsync($"select count(*) from wolverine.wolverine_incoming_envelopes where id = '{messageId}'"))
            .ShouldBe(1, "the inbox keeps one row per message id");
        foreach (var id in copies.Append(messageId))
        {
            (await DeadLettersAsync(id)).ShouldBe(0, "a lost race is retried, never dead-lettered");
        }
    }

    [IntegrationFact]
    public async Task AlertRaised_WrittenFromTheCommittedSchema_IsConsumed_WithTheMilestone()
    {
        // contracts/events/carebridge.monitoring.alert-raised.v1.schema.json: five required properties, camelCase, uuid
        // strings, PascalCase enum names and a date-time, the optional ones omitted or null. Written by hand, so the
        // consumer reads the documented wire format and not only what the shared record serializes to.
        using var client = fixture.CreateClient(Personas.Cora);
        var (alertId, caseId, milestoneId) = (Guid.CreateVersion7(), Guid.CreateVersion7(), Guid.CreateVersion7());
        var json = $$"""
            {
              "alertId": "{{alertId}}",
              "caseId": "{{caseId}}",
              "alertType": "MissedMilestone",
              "severity": "High",
              "raisedAt": "2026-11-30T00:00:00.123456+00:00",
              "ruleCode": null,
              "milestoneId": "{{milestoneId}}"
            }
            """;

        await fixture.SendJsonAsync<AlertRaised>(json);

        var task = await WaitForTaskAsync(client, caseId);
        task.GetProperty("alertId").GetGuid().ShouldBe(alertId);
        task.GetProperty("milestoneId").GetGuid().ShouldBe(milestoneId);
        task.GetProperty("type").GetString().ShouldBe("missedMilestoneFollowUp");
        task.GetProperty("priority").GetString().ShouldBe("high");
        task.GetProperty("dueAt").GetDateTimeOffset().ShouldBe(DateTimeOffset.Parse("2026-11-30T04:00:00.123456+00:00", System.Globalization.CultureInfo.InvariantCulture));
    }

    [IntegrationFact]
    public async Task AlertRaised_ForAMissedMilestoneWithoutTheMilestone_IsDeadLetteredAtOnce_AndCreatesNothing()
    {
        var alert = Raised(AlertSeverity.High) with
        {
            AlertType = AlertType.MissedMilestone,
            RuleCode = null,
            RuleVersion = null,
            ObservationId = null,
        };

        var messageId = await fixture.SendAsync(alert);

        await Eventually.UntilAsync(
            async _ => await DeadLettersAsync(messageId) == 1,
            Timeout,
            "an event that breaks the producer's contract is dead-lettered",
            cancellationToken: CancellationToken);
        (await CountAsync($"select count(*) from care_tasks where alert_id = '{alert.AlertId}'")).ShouldBe(0);
    }

    private static AlertRaised Raised(AlertSeverity severity) =>
        new(
            Guid.CreateVersion7(),
            Guid.CreateVersion7(),
            AlertType.Threshold,
            severity,
            new DateTimeOffset(2026, 12, 1, 8, 0, 0, TimeSpan.Zero),
            "threshold.oxygen-saturation",
            1,
            Guid.CreateVersion7());

    private static Task<JsonElement> WaitForTaskAsync(HttpClient client, Guid caseId) =>
        Eventually.ReturnsAsync(
            async _ =>
            {
                var page = JsonElement.Parse(await client.GetStringAsync($"/api/v1/tasks?caseId={caseId}", CancellationToken));
                return page.GetProperty("items").EnumerateArray().FirstOrDefault();
            },
            task => task.ValueKind == JsonValueKind.Object,
            Timeout,
            "the alert creates a task",
            cancellationToken: CancellationToken);

    private Task<long> CountAsync(string sql) => CoordinationIntegrationFixture.ScalarAsync(fixture.Database, sql);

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
