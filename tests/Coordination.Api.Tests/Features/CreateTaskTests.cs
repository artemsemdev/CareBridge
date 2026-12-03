using System.Net;
using CareBridge.BuildingBlocks.Testing.Auth;
using CareBridge.BuildingBlocks.Testing.Categories;
using Coordination.Api.Tests.Infrastructure;
using Coordination.Domain.CareTasks;
using Published = Coordination.Contracts;

namespace Coordination.Api.Tests.Features;

/// <summary><c>POST /api/v1/tasks</c>: a coordinator's task, validated by the domain, stored once per Idempotency-Key.</summary>
[Collection(CoordinationApiTestGroup.Name)]
public sealed class CreateTaskTests(CoordinationApiFactory factory)
{
    private static CancellationToken CancellationToken => TestContext.Current.CancellationToken;

    [IntegrationFact]
    public async Task Create_ValidTask_Returns201_WithLocationETagAndTheSlaDueDate()
    {
        using var client = factory.CreateClient(Personas.Cora);
        var caseId = Guid.CreateVersion7();
        var before = DateTimeOffset.UtcNow;

        using var response = await TaskApi.PostAsync(client, TaskApi.NewTask(caseId, priority: "high"));

        response.StatusCode.ShouldBe(HttpStatusCode.Created, await response.Content.ReadAsStringAsync(CancellationToken));
        var task = await TaskApi.ReadAsync<Coordination.Api.Features.Shared.TaskResponse>(response);
        response.Headers.Location.ShouldNotBeNull().ToString().ShouldBe($"/api/v1/tasks/{task.Id}");
        response.Headers.ETag.ShouldNotBeNull().ToString().ShouldBe(task.Etag);
        task.ShouldSatisfyAllConditions(
            () => task.CaseId.ShouldBe(caseId),
            () => task.Type.ShouldBe(TaskType.Manual),
            () => task.Priority.ShouldBe(TaskPriority.High),
            () => task.Status.ShouldBe(CareTaskStatus.Open),
            () => task.AssigneeId.ShouldBeNull(),
            () => task.AlertId.ShouldBeNull(),
            () => task.Overdue.ShouldBeFalse(),
            () => task.DueAt.ShouldBe(task.OpenedAt + TimeSpan.FromHours(4), "the High SLA from creation"),
            () => task.OpenedAt.ShouldBeGreaterThanOrEqualTo(before.AddSeconds(-1)));
        (await TaskApi.GetAsync(client, task.Id)).ShouldBeEquivalentTo(task);
    }

    [IntegrationFact]
    public async Task Create_WithItsOwnDueDate_KeepsIt_AndPublishesTaskCreated()
    {
        using var client = factory.CreateClient(Personas.Cora);
        var caseId = Guid.CreateVersion7();
        var due = new DateTimeOffset(DateTime.UtcNow.Date.AddDays(2).AddHours(12), TimeSpan.Zero);

        var (task, session) = await factory.TrackAsync(() => TaskApi.CreateAsync(client, TaskApi.NewTask(caseId, "low", due)));

        task.DueAt.ShouldBe(due);
        session.SentEvents<Published.TaskCreated>().ShouldHaveSingleItem().ShouldBe(new Published.TaskCreated(
            task.Id, caseId, "manual", Published.TaskPriority.Low, due, task.OpenedAt));
        session.SentEvents().Count.ShouldBe(1, "a new task is unassigned: no task-assigned");
    }

    [IntegrationFact]
    public async Task Create_SameKeyTwice_StoresOnceAndReplaysTheFirstResponse()
    {
        using var client = factory.CreateClient(Personas.Cora);
        var caseId = Guid.CreateVersion7();
        var key = TaskApi.NewKey();

        using var first = await TaskApi.PostAsync(client, TaskApi.NewTask(caseId), key);
        using var second = await TaskApi.PostAsync(client, TaskApi.NewTask(caseId), key);

        second.StatusCode.ShouldBe(HttpStatusCode.Created);
        (await second.Content.ReadAsStringAsync(CancellationToken)).ShouldBe(await first.Content.ReadAsStringAsync(CancellationToken));
        second.Headers.ETag.ShouldBe(first.Headers.ETag);
        (await TaskApi.ScalarAsync(factory.Database, "select count(*) from care_tasks where case_id = @id", caseId)).ShouldBe(1L);
    }

    [IntegrationFact]
    public async Task Create_WithoutIdempotencyKey_Returns400AndStoresNothing()
    {
        using var client = factory.CreateClient(Personas.Cora);
        var caseId = Guid.CreateVersion7();

        using var response = await TaskApi.PostAsync(client, TaskApi.NewTask(caseId), idempotencyKey: string.Empty);

        (await TaskApi.ShouldBeProblemAsync(response, HttpStatusCode.BadRequest)).GetRawText().ShouldContain("Idempotency-Key");
        (await TaskApi.ScalarAsync(factory.Database, "select count(*) from care_tasks where case_id = @id", caseId)).ShouldBe(0L);
    }

    public static TheoryData<string, string> InvalidBodies => new()
    {
        { """{ "title": "Call", "priority": "low" }""", "caseId" },
        { """{ "caseId": "00000000-0000-0000-0000-000000000000", "title": "Call", "priority": "low" }""", "caseId" },
        { """{ "caseId": "019ae0d4-5c6a-7b21-9d3e-4f5a6b7c8d90", "priority": "low" }""", "title" },
        { """{ "caseId": "019ae0d4-5c6a-7b21-9d3e-4f5a6b7c8d90", "title": "   ", "priority": "low" }""", "title" },
        { """{ "caseId": "019ae0d4-5c6a-7b21-9d3e-4f5a6b7c8d90", "title": "Call" }""", "priority" },
        { """{ "caseId": "019ae0d4-5c6a-7b21-9d3e-4f5a6b7c8d90", "title": "Call", "priority": "low", "dueAt": "2020-01-01T00:00:00Z" }""", "dueAt" },
        { """{ "caseId": "019ae0d4-5c6a-7b21-9d3e-4f5a6b7c8d90", "title": "Call", "priority": "low", "dueAt": "2099-01-01T00:00:00Z" }""", "dueAt" },
    };

    [IntegrationTheory]
    [MemberData(nameof(InvalidBodies))]
    public async Task Create_InvalidBody_Returns400OnTheField(string json, string field)
    {
        using var client = factory.CreateClient(Personas.Cora);
        using var request = new HttpRequestMessage(HttpMethod.Post, "/api/v1/tasks")
        {
            Content = new StringContent(json, System.Text.Encoding.UTF8, "application/json"),
        };
        request.Headers.Add("Idempotency-Key", TaskApi.NewKey());

        using var response = await client.SendAsync(request, CancellationToken);

        (await TaskApi.ShouldBeValidationProblemAsync(response)).Keys.ShouldContain(key => string.Equals(key, field, StringComparison.OrdinalIgnoreCase));
    }

    [IntegrationFact]
    public async Task Create_WithAnUnknownPriority_Returns400()
    {
        using var client = factory.CreateClient(Personas.Cora);

        using var response = await TaskApi.PostAsync(client, TaskApi.NewTask(Guid.CreateVersion7(), priority: "critical"));

        await TaskApi.ShouldBeProblemAsync(response, HttpStatusCode.BadRequest);
    }
}
