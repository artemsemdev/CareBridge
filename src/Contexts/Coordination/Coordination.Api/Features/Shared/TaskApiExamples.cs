using System.Text.Json.Nodes;
using Microsoft.AspNetCore.OpenApi;
using Microsoft.OpenApi;
using static Coordination.Api.Features.Shared.OpenApiExamples;

namespace Coordination.Api.Features.Shared;

/// <summary>
/// The examples of the task endpoints in the OpenAPI document: a response for each operation, a request where there is a
/// body, and the problems it answers on purpose. All data is synthetic (ADR-010); the users are the synthetic personas'
/// subjects. The SPA's generated MSW handlers answer with these examples (docs/developer/api-conventions.md, section 6),
/// so they are valid instances of their schemas.
/// </summary>
internal static class TaskApiExamples
{
    private const string TaskId = "019ae1b2-4c5d-7e6f-8a7b-9c0d1e2f3a01";

    private const string TaskPath = "/api/v1/tasks/" + TaskId;

    private const string CriticalAlertTask = """
        {
          "id": "019ae1b2-4c5d-7e6f-8a7b-9c0d1e2f3a01",
          "caseId": "019ae0d4-5c6a-7b21-9d3e-4f5a6b7c8d90",
          "type": "alertFollowUp",
          "title": "Review Critical threshold alert: threshold.oxygen-saturation",
          "description": "Monitoring raised a Critical threshold alert on 2026-12-01 08:00 UTC (rule threshold.oxygen-saturation). Open the alert for the reading, contact the patient and record what was done.",
          "priority": "urgent",
          "status": "open",
          "alertId": "019ae1a0-7b2c-7d3e-8f40-5a6b7c8d9e01",
          "milestoneId": null,
          "assigneeId": null,
          "assignedAt": null,
          "dueAt": "2026-12-01T09:00:01.204518+00:00",
          "overdue": false,
          "openedAt": "2026-12-01T08:00:01.512907+00:00",
          "startedAt": null,
          "deferredAt": null,
          "completedAt": null,
          "completedBy": null,
          "canceledAt": null,
          "canceledBy": null,
          "etag": "\"5120\""
        }
        """;

    private const string MissedMilestoneTask = """
        {
          "id": "019ae1b2-4c5d-7e6f-8a7b-9c0d1e2f3a02",
          "caseId": "019ae0d4-5c6a-7b21-9d3e-4f5a6b7c8d91",
          "type": "missedMilestoneFollowUp",
          "title": "Follow up on missed milestone",
          "description": "Monitoring raised a High alert on 2026-12-01 06:00 UTC because a care-plan milestone was missed. Contact the patient and catch up on the milestone; completing this task reports the milestone to care management.",
          "priority": "high",
          "status": "inProgress",
          "alertId": "019ae1a0-7b2c-7d3e-8f40-5a6b7c8d9e05",
          "milestoneId": "019ae0d4-6d7e-7f80-9a1b-2c3d4e5f6a70",
          "assigneeId": "synthetic-persona-cora",
          "assignedAt": "2026-12-01T08:30:44.920113+00:00",
          "dueAt": "2026-12-01T10:00:00.118204+00:00",
          "overdue": false,
          "openedAt": "2026-12-01T06:00:00.402981+00:00",
          "startedAt": "2026-12-01T08:30:44.920113+00:00",
          "deferredAt": null,
          "completedAt": null,
          "completedBy": null,
          "canceledAt": null,
          "canceledBy": null,
          "etag": "\"5131\""
        }
        """;

    /// <summary>The examples of <c>GET /api/v1/tasks</c>.</summary>
    public static Task ListTasks(OpenApiOperation operation, OpenApiOperationTransformerContext context, CancellationToken cancellationToken)
    {
        SetResponseExample(operation, "200", Json, new JsonObject
        {
            ["items"] = new JsonArray(JsonNode.Parse(CriticalAlertTask), JsonNode.Parse(MissedMilestoneTask)),
            ["nextCursor"] = "CfDJ8Example-cursor",
            ["hasMore"] = true,
        }.ToJsonString());
        SetResponseExample(operation, "400", ProblemJson, ValidationProblem(
            "status", "The status must be one of: open, inProgress, completed, deferred, canceled.", "/api/v1/tasks"));
        return Task.CompletedTask;
    }

    /// <summary>The examples of <c>GET /api/v1/tasks/{id}</c>.</summary>
    public static Task GetTask(OpenApiOperation operation, OpenApiOperationTransformerContext context, CancellationToken cancellationToken)
    {
        SetResponseExample(operation, "200", Json, CriticalAlertTask);
        SetResponseExample(operation, "404", ProblemJson, Problem(404, "Not Found", $"Task {TaskId} does not exist.", TaskPath));
        return Task.CompletedTask;
    }

    /// <summary>The examples of <c>POST /api/v1/tasks</c>.</summary>
    public static Task CreateTask(OpenApiOperation operation, OpenApiOperationTransformerContext context, CancellationToken cancellationToken)
    {
        SetRequestExample(operation, """
            {
              "caseId": "019ae0d4-5c6a-7b21-9d3e-4f5a6b7c8d90",
              "title": "Call to confirm the medication review appointment",
              "description": "Confirm the time and that the patient brings the medication list.",
              "priority": "medium",
              "dueAt": "2026-12-02T12:00:00+00:00"
            }
            """);
        SetResponseExample(operation, "201", Json, """
            {
              "id": "019ae1b2-4c5d-7e6f-8a7b-9c0d1e2f3a03",
              "caseId": "019ae0d4-5c6a-7b21-9d3e-4f5a6b7c8d90",
              "type": "manual",
              "title": "Call to confirm the medication review appointment",
              "description": "Confirm the time and that the patient brings the medication list.",
              "priority": "medium",
              "status": "open",
              "alertId": null,
              "milestoneId": null,
              "assigneeId": null,
              "assignedAt": null,
              "dueAt": "2026-12-02T12:00:00+00:00",
              "overdue": false,
              "openedAt": "2026-12-01T09:14:27.731052+00:00",
              "startedAt": null,
              "deferredAt": null,
              "completedAt": null,
              "completedBy": null,
              "canceledAt": null,
              "canceledBy": null,
              "etag": "\"5140\""
            }
            """);
        SetResponseExample(operation, "400", ProblemJson, ValidationProblem(
            "dueAt", "The due date must be in the future.", "/api/v1/tasks"));
        return Task.CompletedTask;
    }

    /// <summary>The examples of <c>POST /api/v1/tasks/{id}:start</c>.</summary>
    public static Task StartTask(OpenApiOperation operation, OpenApiOperationTransformerContext context, CancellationToken cancellationToken)
    {
        var started = JsonNode.Parse(CriticalAlertTask)!;
        started["status"] = "inProgress";
        started["assigneeId"] = "synthetic-persona-cora";
        started["assignedAt"] = "2026-12-01T08:05:10.003417+00:00";
        started["startedAt"] = "2026-12-01T08:05:10.003417+00:00";
        started["etag"] = "\"5121\"";
        SetResponseExample(operation, "200", Json, started.ToJsonString());
        SetCommandProblems(operation, ":start", "Task " + TaskId + " is Deferred; starting it is not allowed in that status.");
        SetResponseExample(operation, "403", ProblemJson, Problem(
            403,
            "Forbidden",
            $"Task {TaskId} is assigned to someone else. Reassign it before starting it.",
            TaskPath + ":start",
            "task.assigned-to-another"));
        return Task.CompletedTask;
    }

    /// <summary>The examples of <c>POST /api/v1/tasks/{id}:complete</c>.</summary>
    public static Task CompleteTask(OpenApiOperation operation, OpenApiOperationTransformerContext context, CancellationToken cancellationToken)
    {
        var completed = JsonNode.Parse(MissedMilestoneTask)!;
        completed["status"] = "completed";
        completed["completedAt"] = "2026-12-01T09:02:31.554820+00:00";
        completed["completedBy"] = "synthetic-persona-cora";
        completed["etag"] = "\"5132\"";
        SetResponseExample(operation, "200", Json, completed.ToJsonString());
        SetCommandProblems(operation, ":complete", "Task " + TaskId + " is Open; completing it is not allowed in that status.");
        SetResponseExample(operation, "403", ProblemJson, Problem(
            403,
            "Forbidden",
            $"Only the assignee completes task {TaskId}. Reassign it to complete it.",
            TaskPath + ":complete",
            "task.only-assignee-completes"));
        return Task.CompletedTask;
    }

    /// <summary>The examples of <c>POST /api/v1/tasks/{id}:defer</c>.</summary>
    public static Task DeferTask(OpenApiOperation operation, OpenApiOperationTransformerContext context, CancellationToken cancellationToken)
    {
        var deferred = JsonNode.Parse(MissedMilestoneTask)!;
        deferred["status"] = "deferred";
        deferred["deferredAt"] = "2026-12-01T09:40:00.611237+00:00";
        deferred["etag"] = "\"5133\"";
        SetResponseExample(operation, "200", Json, deferred.ToJsonString());
        SetCommandProblems(operation, ":defer", "Task " + TaskId + " is Completed; deferring it is not allowed in that status.");
        return Task.CompletedTask;
    }

    /// <summary>The examples of <c>POST /api/v1/tasks/{id}:reopen</c>.</summary>
    public static Task ReopenTask(OpenApiOperation operation, OpenApiOperationTransformerContext context, CancellationToken cancellationToken)
    {
        var reopened = JsonNode.Parse(MissedMilestoneTask)!;
        reopened["status"] = "open";
        reopened["etag"] = "\"5134\"";
        SetResponseExample(operation, "200", Json, reopened.ToJsonString());
        SetCommandProblems(operation, ":reopen", "Task " + TaskId + " is Canceled; reopening it is not allowed in that status.");
        return Task.CompletedTask;
    }

    /// <summary>The examples of <c>POST /api/v1/tasks/{id}:cancel</c>.</summary>
    public static Task CancelTask(OpenApiOperation operation, OpenApiOperationTransformerContext context, CancellationToken cancellationToken)
    {
        var canceled = JsonNode.Parse(CriticalAlertTask)!;
        canceled["status"] = "canceled";
        canceled["canceledAt"] = "2026-12-01T08:20:13.118900+00:00";
        canceled["canceledBy"] = "synthetic-persona-cora";
        canceled["etag"] = "\"5122\"";
        SetResponseExample(operation, "200", Json, canceled.ToJsonString());
        SetCommandProblems(operation, ":cancel", "Task " + TaskId + " is Completed; canceling it is not allowed in that status.");
        return Task.CompletedTask;
    }

    /// <summary>The examples of <c>POST /api/v1/tasks/{id}:assign</c>.</summary>
    public static Task AssignTask(OpenApiOperation operation, OpenApiOperationTransformerContext context, CancellationToken cancellationToken)
    {
        SetRequestExample(operation, """{ "assigneeId": "synthetic-persona-cora" }""");
        var assigned = JsonNode.Parse(CriticalAlertTask)!;
        assigned["assigneeId"] = "synthetic-persona-cora";
        assigned["assignedAt"] = "2026-12-01T08:03:55.270014+00:00";
        assigned["etag"] = "\"5121\"";
        SetResponseExample(operation, "200", Json, assigned.ToJsonString());
        SetResponseExample(operation, "400", ProblemJson, ValidationProblem(
            "assigneeId", "An assignee is a user's subject of 1 to 256 characters without white space.", TaskPath + ":assign"));
        SetCommandProblems(operation, ":assign", "Task " + TaskId + " is Completed; assigning it is not allowed in that status.");
        return Task.CompletedTask;
    }

    /// <summary>The examples of <c>GET /api/v1/tasks:summarize</c>.</summary>
    public static Task SummarizeTasks(OpenApiOperation operation, OpenApiOperationTransformerContext context, CancellationToken cancellationToken)
    {
        SetResponseExample(operation, "200", Json, """
            {
              "open": 7,
              "inProgress": 3,
              "deferred": 1,
              "overdue": 2,
              "dueSoon": 4,
              "unassigned": 5,
              "total": 11
            }
            """);
        SetResponseExample(operation, "400", ProblemJson, ValidationProblem(
            "caseId", "The caseId must not be the empty GUID.", "/api/v1/tasks:summarize"));
        return Task.CompletedTask;
    }

    private static void SetCommandProblems(OpenApiOperation operation, string method, string conflict)
    {
        var instance = TaskPath + method;
        SetResponseExample(operation, "404", ProblemJson, Problem(404, "Not Found", $"Task {TaskId} does not exist.", instance));
        SetResponseExample(operation, "409", ProblemJson, Problem(409, "Conflict", conflict, instance));
        SetResponseExample(operation, "412", ProblemJson, Problem(
            412,
            "Precondition Failed",
            $"Task {TaskId} changed since the If-Match version was read. Read it again and repeat the change if it still applies.",
            instance));
        SetResponseExample(operation, "428", ProblemJson, Problem(
            428,
            "Precondition Required",
            TaskCommandResponses.PreconditionRequiredDetail,
            instance));
    }
}
