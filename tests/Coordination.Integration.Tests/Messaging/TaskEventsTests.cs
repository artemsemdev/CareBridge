using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using CareBridge.BuildingBlocks.Contracts;
using CareBridge.BuildingBlocks.Messaging.Outbox;
using CareBridge.BuildingBlocks.Security;
using CareBridge.BuildingBlocks.Testing.Auth;
using CareBridge.BuildingBlocks.Testing.Categories;
using CareBridge.BuildingBlocks.Testing.Waiting;
using Coordination.Contracts;
using Coordination.Integration.Tests.Infrastructure;
using AlertRaised = Monitoring.Contracts.AlertRaised;
using AlertSeverity = Monitoring.Contracts.AlertSeverity;
using AlertType = Monitoring.Contracts.AlertType;

namespace Coordination.Integration.Tests.Messaging;

/// <summary>
/// The task's events end to end, through the outbox to Service Bus under their versioned names: a missed-milestone
/// alert's task started by a coordinator publishes <c>task-assigned</c> and <c>task-status-changed</c>, and completing it
/// publishes <c>task-completed</c> with the alert and the milestone, which care-management consumes (#79); the events
/// carry no free text and the outbox drains. Every identifier is synthetic.
/// </summary>
[Collection(CoordinationIntegrationTestGroup.Name)]
public sealed class TaskEventsTests(CoordinationIntegrationFixture fixture, ITestOutputHelper output)
{
    private const string Outbox = "select count(*) from wolverine.wolverine_outgoing_envelopes";

    private static readonly TimeSpan Timeout = TimeSpan.FromSeconds(30);

    private static CancellationToken CancellationToken => TestContext.Current.CancellationToken;

    [IntegrationFact]
    public async Task MissedMilestoneTask_StartedAndCompleted_PublishesTheLifecycle_AndTaskCompletedWithTheMilestone()
    {
        using var cora = fixture.CreateClient(Personas.Cora);
        var milestoneId = Guid.CreateVersion7();
        var alert = new AlertRaised(
            Guid.CreateVersion7(),
            Guid.CreateVersion7(),
            AlertType.MissedMilestone,
            AlertSeverity.High,
            DateTimeOffset.UtcNow.AddMinutes(-1),
            MilestoneId: milestoneId);
        await fixture.SendAsync(alert);
        var task = await Eventually.ReturnsAsync(
            async _ => JsonElement.Parse(await cora.GetStringAsync($"/api/v1/tasks?caseId={alert.CaseId}", CancellationToken))
                .GetProperty("items").EnumerateArray().FirstOrDefault(),
            item => item.ValueKind == JsonValueKind.Object,
            Timeout,
            "the alert creates a task",
            cancellationToken: CancellationToken);
        var taskId = task.GetProperty("id").GetGuid();
        var coraId = SubjectUserIds.FromSubject(Personas.Cora.Subject);

        var started = await CommandAsync(cora, taskId, "start", task.GetProperty("etag").GetString()!);
        var completed = await CommandAsync(cora, taskId, "complete", started.GetProperty("etag").GetString()!);

        var assigned = await fixture.ReadTapAsync(CoordinationIntegrationFixture.TaskAssignedTopic, taskId, Timeout);
        assigned.Subject.ShouldBe("carebridge.coordination.task-assigned.v1");
        Read<TaskAssigned>(assigned.Body.ToString()).ShouldBe(new TaskAssigned(
            taskId,
            alert.CaseId,
            coraId,
            TaskPriority.High,
            task.GetProperty("dueAt").GetDateTimeOffset(),
            started.GetProperty("assignedAt").GetDateTimeOffset()));

        var changed = (await fixture.ReadTapAsync(CoordinationIntegrationFixture.TaskStatusChangedTopic, taskId, 2, Timeout))
            .Select(change => Read<TaskStatusChanged>(change.Body.ToString()));
        changed.Select(change => (change.PreviousStatus, change.Status)).ShouldBe(
            [(CareTaskStatus.Open, CareTaskStatus.InProgress), (CareTaskStatus.InProgress, CareTaskStatus.Completed)],
            ignoreOrder: true);

        var message = await fixture.ReadTapAsync(CoordinationIntegrationFixture.TaskCompletedTopic, taskId, Timeout);
        message.Subject.ShouldBe("carebridge.coordination.task-completed.v1");
        message.ApplicationProperties[CloudEventProperties.DataVersion].ShouldBe("1");
        Read<TaskCompleted>(message.Body.ToString()).ShouldBe(new TaskCompleted(
            taskId,
            alert.CaseId,
            coraId,
            completed.GetProperty("completedAt").GetDateTimeOffset(),
            alert.AlertId,
            milestoneId));
        message.Body.ToString().ShouldNotContain(Personas.Cora.Subject, Case.Insensitive, "events carry user ids, not subjects");
        await Eventually.UntilAsync(
            async _ => await CoordinationIntegrationFixture.ScalarAsync(fixture.Database, Outbox) == 0,
            Timeout,
            "the outbox drains",
            cancellationToken: CancellationToken);
        output.WriteLine($"Task {taskId}: {message.Subject} delivered as message {message.MessageId}; outbox drained.");
    }

    [IntegrationFact]
    public async Task CreateTask_PublishesTaskCreated_WithoutTheTitleOrDescription()
    {
        using var cora = fixture.CreateClient(Personas.Cora);
        var caseId = Guid.CreateVersion7();
        using var request = new HttpRequestMessage(HttpMethod.Post, "/api/v1/tasks")
        {
            Content = JsonContent.Create(new { caseId, title = "Call about the scale readings", description = "Synthetic note.", priority = "low" }),
        };
        request.Headers.Add("Idempotency-Key", Guid.NewGuid().ToString("N"));

        using var response = await cora.SendAsync(request, CancellationToken);
        response.StatusCode.ShouldBe(HttpStatusCode.Created, await response.Content.ReadAsStringAsync(CancellationToken));
        var taskId = JsonElement.Parse(await response.Content.ReadAsStringAsync(CancellationToken)).GetProperty("id").GetGuid();

        var message = await fixture.ReadTapAsync(CoordinationIntegrationFixture.TaskCreatedTopic, taskId, Timeout);

        var created = Read<TaskCreated>(message.Body.ToString());
        created.CaseId.ShouldBe(caseId);
        created.TaskTypeCode.ShouldBe("manual");
        created.Priority.ShouldBe(TaskPriority.Low);
        created.AlertId.ShouldBeNull();
        message.Body.ToString().ShouldNotContain("scale readings");
        message.Body.ToString().ShouldNotContain("Synthetic note");
    }

    private static T Read<T>(string json)
        where T : class => JsonSerializer.Deserialize<T>(json, IntegrationEventJson.Options).ShouldNotBeNull();

    private static async Task<JsonElement> CommandAsync(HttpClient client, Guid id, string method, string etag)
    {
        using var request = new HttpRequestMessage(HttpMethod.Post, $"/api/v1/tasks/{id}:{method}");
        request.Headers.TryAddWithoutValidation("If-Match", etag);

        using var response = await client.SendAsync(request, CancellationToken);

        var body = await response.Content.ReadAsStringAsync(CancellationToken);
        response.StatusCode.ShouldBe(HttpStatusCode.OK, body);
        return JsonElement.Parse(body);
    }
}
