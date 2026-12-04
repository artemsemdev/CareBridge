using System.Net;
using CareBridge.BuildingBlocks.Security;
using CareBridge.BuildingBlocks.Testing.Auth;
using CareBridge.BuildingBlocks.Testing.Categories;
using Coordination.Api.Features.Shared;
using Coordination.Api.Tests.Infrastructure;
using Coordination.Domain.CareTasks;
using Published = Coordination.Contracts;

namespace Coordination.Api.Tests.Features;

/// <summary>
/// The task commands over HTTP: the lifecycle (<c>:start</c>, <c>:complete</c>, <c>:defer</c>, <c>:reopen</c>,
/// <c>:cancel</c>) and <c>:assign</c>, under optimistic concurrency (<c>428</c> without <c>If-Match</c>, <c>412</c> when
/// stale), with <c>409</c> for a move the status does not allow, <c>403</c> for a move a rule about the task forbids the
/// caller, and the events each publishes through the outbox.
/// </summary>
[Collection(CoordinationApiTestGroup.Name)]
public sealed class TaskCommandTests(CoordinationApiFactory factory)
{
    private static CancellationToken CancellationToken => TestContext.Current.CancellationToken;

    public static TheoryData<string> Methods => ["start", "complete", "defer", "reopen", "cancel", "assign"];

    [IntegrationFact]
    public async Task StartThenComplete_AssignsTheCaller_AndPublishesTheLifecycle()
    {
        using var cora = factory.CreateClient(Personas.Cora);
        var task = await TaskApi.CreateAsync(cora);

        var (started, startSession) = await factory.TrackAsync(() => TaskApi.ChangedAsync(cora, task, "start"));
        var (completed, completeSession) = await factory.TrackAsync(() => TaskApi.ChangedAsync(cora, started, "complete"));

        started.Status.ShouldBe(CareTaskStatus.InProgress);
        started.AssigneeId.ShouldBe(Personas.Cora.Subject);
        started.Etag.ShouldNotBe(task.Etag);
        var coraId = SubjectUserIds.FromSubject(Personas.Cora.Subject);
        // Two topics: the outbox does not order the sends across them, and Service Bus would not keep that order anyway.
        startSession.SentEvents().ShouldBe(
            [
                new Published.TaskAssigned(task.Id, task.CaseId, coraId, Published.TaskPriority.Medium, task.DueAt, started.AssignedAt!.Value),
                new Published.TaskStatusChanged(task.Id, task.CaseId, Published.CareTaskStatus.InProgress, Published.CareTaskStatus.Open, started.StartedAt!.Value),
            ],
            ignoreOrder: true);

        completed.Status.ShouldBe(CareTaskStatus.Completed);
        completed.CompletedBy.ShouldBe(Personas.Cora.Subject);
        completeSession.SentEvents().ShouldBe(
            [
                new Published.TaskStatusChanged(task.Id, task.CaseId, Published.CareTaskStatus.Completed, Published.CareTaskStatus.InProgress, completed.CompletedAt!.Value),
                new Published.TaskCompleted(task.Id, task.CaseId, coraId, completed.CompletedAt!.Value),
            ],
            ignoreOrder: true);
        (await TaskApi.GetAsync(cora, task.Id)).ShouldBeEquivalentTo(completed);
    }

    [IntegrationFact]
    public async Task DeferReopenCancel_FollowTheLifecycle()
    {
        using var cora = factory.CreateClient(Personas.Cora);
        var task = await TaskApi.CreateAsync(cora);

        var deferred = await TaskApi.ChangedAsync(cora, task, "defer");
        var reopened = await TaskApi.ChangedAsync(cora, deferred, "reopen");
        var canceled = await TaskApi.ChangedAsync(cora, reopened, "cancel");

        deferred.Status.ShouldBe(CareTaskStatus.Deferred);
        deferred.DeferredAt.ShouldNotBeNull();
        reopened.Status.ShouldBe(CareTaskStatus.Open);
        canceled.Status.ShouldBe(CareTaskStatus.Canceled);
        canceled.CanceledBy.ShouldBe(Personas.Cora.Subject);
    }

    [IntegrationTheory]
    [MemberData(nameof(Methods))]
    public async Task Command_WithoutIfMatch_Returns428(string method)
    {
        using var cora = factory.CreateClient(Personas.Cora);
        var task = await TaskApi.CreateAsync(cora);

        using var response = await TaskApi.CommandAsync(cora, task.Id, method, ifMatch: null, AssignBody(method));

        await TaskApi.ShouldBeProblemAsync(response, HttpStatusCode.PreconditionRequired);
        (await TaskApi.GetAsync(cora, task.Id)).Etag.ShouldBe(task.Etag);
    }

    [IntegrationTheory]
    [MemberData(nameof(Methods))]
    public async Task Command_WithAStaleETag_Returns412_WithTheCurrentETag(string method)
    {
        using var cora = factory.CreateClient(Personas.Cora);
        var task = await TaskApi.CreateAsync(cora);
        var changed = await TaskApi.ChangedAsync(cora, task, "defer");
        changed = await TaskApi.ChangedAsync(cora, changed, "reopen");

        using var response = await TaskApi.CommandAsync(cora, task.Id, method, task.Etag, AssignBody(method));

        await TaskApi.ShouldBeProblemAsync(response, HttpStatusCode.PreconditionFailed);
        response.Headers.ETag.ShouldNotBeNull().ToString().ShouldBe(changed.Etag);
    }

    [IntegrationTheory]
    [MemberData(nameof(Methods))]
    public async Task Command_OnAMissingTask_Returns404(string method)
    {
        using var cora = factory.CreateClient(Personas.Cora);

        using var response = await TaskApi.CommandAsync(cora, Guid.CreateVersion7(), method, "\"1\"", AssignBody(method));

        await TaskApi.ShouldBeProblemAsync(response, HttpStatusCode.NotFound);
    }

    [IntegrationTheory]
    [InlineData("complete")]
    [InlineData("reopen")]
    public async Task Command_NotAllowedInTheStatus_Returns409_AndChangesNothing(string method)
    {
        using var cora = factory.CreateClient(Personas.Cora);
        var task = await TaskApi.CreateAsync(cora);

        using var response = await TaskApi.CommandAsync(cora, task.Id, method, task.Etag);

        var problem = await TaskApi.ShouldBeProblemAsync(response, HttpStatusCode.Conflict);
        problem.GetProperty("detail").GetString().ShouldBe($"Task {task.Id} is Open; {(method == "complete" ? "completing" : "reopening")} it is not allowed in that status.");
        (await TaskApi.GetAsync(cora, task.Id)).ShouldBeEquivalentTo(task);
    }

    [IntegrationTheory]
    [MemberData(nameof(Methods))]
    public async Task Command_OnACanceledTask_Returns409(string method)
    {
        using var cora = factory.CreateClient(Personas.Cora);
        var canceled = await TaskApi.ChangedAsync(cora, await TaskApi.CreateAsync(cora), "cancel");

        using var response = await TaskApi.CommandAsync(cora, canceled.Id, method, canceled.Etag, AssignBody(method));

        await TaskApi.ShouldBeProblemAsync(response, HttpStatusCode.Conflict);
    }

    [IntegrationFact]
    public async Task Complete_BySomeoneOtherThanTheAssignee_Returns403WithTheRule()
    {
        using var cora = factory.CreateClient(Personas.Cora);
        using var casey = factory.CreateClient(TaskApi.Casey);
        var started = await TaskApi.ChangedAsync(cora, await TaskApi.CreateAsync(cora), "start");

        using var response = await TaskApi.CommandAsync(casey, started.Id, "complete", started.Etag);

        var problem = await TaskApi.ShouldBeProblemAsync(response, HttpStatusCode.Forbidden);
        problem.GetProperty(DomainProblems.RuleExtension).GetString().ShouldBe("task.only-assignee-completes");
        (await TaskApi.GetAsync(cora, started.Id)).Status.ShouldBe(CareTaskStatus.InProgress);
    }

    [IntegrationFact]
    public async Task Start_ATaskAssignedToSomeoneElse_Returns403_UntilItIsReassigned()
    {
        using var cora = factory.CreateClient(Personas.Cora);
        using var casey = factory.CreateClient(TaskApi.Casey);
        var assigned = await TaskApi.AssignedAsync(cora, await TaskApi.CreateAsync(cora), Personas.Cora);

        using var refused = await TaskApi.CommandAsync(casey, assigned.Id, "start", assigned.Etag);
        (await TaskApi.ShouldBeProblemAsync(refused, HttpStatusCode.Forbidden))
            .GetProperty(DomainProblems.RuleExtension).GetString().ShouldBe("task.assigned-to-another");

        var reassigned = await TaskApi.AssignedAsync(casey, assigned, TaskApi.Casey);
        var started = await TaskApi.ChangedAsync(casey, reassigned, "start");
        started.AssigneeId.ShouldBe(TaskApi.Casey.Subject);
    }

    [IntegrationFact]
    public async Task Assign_ByTheOperationsManager_ReassignsAnInProgressTask_AndPublishesTaskAssigned()
    {
        using var cora = factory.CreateClient(Personas.Cora);
        using var omar = factory.CreateClient(Personas.Omar);
        var started = await TaskApi.ChangedAsync(cora, await TaskApi.CreateAsync(cora), "start");

        var (reassigned, session) = await factory.TrackAsync(() => TaskApi.AssignedAsync(omar, started, TaskApi.Casey));

        reassigned.Status.ShouldBe(CareTaskStatus.InProgress);
        reassigned.AssigneeId.ShouldBe(TaskApi.Casey.Subject);
        session.SentEvents().ShouldHaveSingleItem().ShouldBe(new Published.TaskAssigned(
            started.Id,
            started.CaseId,
            SubjectUserIds.FromSubject(TaskApi.Casey.Subject),
            Published.TaskPriority.Medium,
            started.DueAt,
            reassigned.AssignedAt!.Value,
            SubjectUserIds.FromSubject(Personas.Cora.Subject)));
    }

    [IntegrationFact]
    public async Task Assign_ToTheCurrentAssignee_Returns200_ChangesNothing_AndPublishesNothing()
    {
        using var cora = factory.CreateClient(Personas.Cora);
        var assigned = await TaskApi.AssignedAsync(cora, await TaskApi.CreateAsync(cora), Personas.Cora);

        var (again, session) = await factory.TrackAsync(() => TaskApi.AssignedAsync(cora, assigned, Personas.Cora));

        again.ShouldBeEquivalentTo(assigned);
        session.SentEvents().ShouldBeEmpty();
    }

    [IntegrationTheory]
    [InlineData("""{ }""")]
    [InlineData("""{ "assigneeId": "" }""")]
    [InlineData("""{ "assigneeId": "two words" }""")]
    public async Task Assign_InvalidAssignee_Returns400OnTheAssignee(string json)
    {
        using var cora = factory.CreateClient(Personas.Cora);
        var task = await TaskApi.CreateAsync(cora);
        using var request = new HttpRequestMessage(HttpMethod.Post, $"/api/v1/tasks/{task.Id}:assign")
        {
            Content = new StringContent(json, System.Text.Encoding.UTF8, "application/json"),
        };
        request.Headers.TryAddWithoutValidation("If-Match", task.Etag);

        using var response = await cora.SendAsync(request, CancellationToken);

        (await TaskApi.ShouldBeValidationProblemAsync(response)).Keys.ShouldContain(key => string.Equals(key, "assigneeId", StringComparison.OrdinalIgnoreCase));
    }

    [IntegrationFact]
    public async Task Get_AMissingTask_Returns404()
    {
        using var cora = factory.CreateClient(Personas.Cora);

        using var response = await cora.GetAsync($"/api/v1/tasks/{Guid.CreateVersion7()}", CancellationToken);

        await TaskApi.ShouldBeProblemAsync(response, HttpStatusCode.NotFound);
    }

    [IntegrationFact]
    public async Task Get_TheEmptyGuid_Returns400()
    {
        using var cora = factory.CreateClient(Personas.Cora);

        using var response = await cora.GetAsync($"/api/v1/tasks/{Guid.Empty}", CancellationToken);

        await TaskApi.ShouldBeProblemAsync(response, HttpStatusCode.BadRequest);
    }

    private static object? AssignBody(string method) =>
        method == "assign" ? new { assigneeId = TaskApi.Casey.Subject } : null;
}
