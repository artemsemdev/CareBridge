using System.Text.Json.Nodes;
using Microsoft.AspNetCore.OpenApi;
using Microsoft.OpenApi;
using static Insights.Api.Features.Shared.OpenApiExamples;

namespace Insights.Api.Features.Shared;

/// <summary>The examples of the insights operations in the OpenAPI document: synthetic ids and figures.</summary>
internal static class InsightsApiExamples
{
    private const string CaseId = "0190d000-0000-7000-8000-000000900001";

    private const string AsOf = "2026-12-04T09:30:00.000000+00:00";

    /// <summary>The examples of <c>GET /api/v1/insights/dashboard</c>.</summary>
    public static Task GetDashboard(OpenApiOperation operation, OpenApiOperationTransformerContext context, CancellationToken cancellationToken)
    {
        SetResponseExample(
            operation,
            "200",
            Json,
            $$"""
            {
              "asOf": "{{AsOf}}",
              "activeCases": 7,
              "openAlerts": { "total": 4, "critical": 1, "high": 1, "medium": 2, "low": 0, "escalated": 1 },
              "tasks": { "open": 9, "overdue": 2, "unassigned": 3 },
              "missedMilestones": 1,
              "upcomingAppointments": 3,
              "readmissionRisk": { "windowDays": 30, "casesInWindow": 6, "atRiskCases": 2, "readmittedCases": 1 }
            }
            """);
        return Task.CompletedTask;
    }

    /// <summary>The examples of <c>GET /api/v1/insights/cases/{caseId}/timeline</c>.</summary>
    public static Task GetCaseTimeline(OpenApiOperation operation, OpenApiOperationTransformerContext context, CancellationToken cancellationToken)
    {
        var page = new JsonObject
        {
            ["items"] = new JsonArray(
                JsonNode.Parse(
                    $$"""
                    {
                      "eventId": "019a8f3e-7a01-7c3e-9d2f-1b3c5d7e9f02",
                      "caseId": "{{CaseId}}",
                      "category": "task",
                      "eventType": "task-created",
                      "occurredAt": "2026-12-01T08:01:06.004512+00:00",
                      "summary": "Task alert-follow-up created, Urgent priority, due 2026-12-01 09:01 UTC",
                      "severity": null,
                      "carePlanId": null,
                      "milestoneId": null,
                      "observationId": null,
                      "alertId": "019a8f3e-5f10-7c22-8b11-2a4c6e8f0b13",
                      "taskId": "019a8f3e-6f44-7a18-8c90-4d2e6f8a0c35",
                      "appointmentId": null,
                      "notificationId": null
                    }
                    """),
                JsonNode.Parse(
                    $$"""
                    {
                      "eventId": "019a8f3e-5f10-7c22-8b11-2a4c6e8f0b14",
                      "caseId": "{{CaseId}}",
                      "category": "alert",
                      "eventType": "alert-raised",
                      "occurredAt": "2026-12-01T08:01:05.120318+00:00",
                      "summary": "Critical threshold alert raised (rule threshold.oxygen-saturation)",
                      "severity": "critical",
                      "carePlanId": null,
                      "milestoneId": null,
                      "observationId": "019a8f3e-5e01-7b10-8a00-1f2e3d4c5b6a",
                      "alertId": "019a8f3e-5f10-7c22-8b11-2a4c6e8f0b13",
                      "taskId": null,
                      "appointmentId": null,
                      "notificationId": null
                    }
                    """)),
            ["nextCursor"] = "CfDJ8Example-cursor",
            ["hasMore"] = true,
        };
        SetResponseExample(operation, "200", Json, page.ToJsonString());
        SetResponseExample(
            operation,
            "400",
            ProblemJson,
            ValidationProblem(
                "category",
                "The category must be one of: case, carePlan, observation, alert, task, appointment, notification.",
                $"/api/v1/insights/cases/{CaseId}/timeline"));
        return Task.CompletedTask;
    }

    /// <summary>The examples of <c>GET /api/v1/insights/alert-stats</c>.</summary>
    public static Task GetAlertStats(OpenApiOperation operation, OpenApiOperationTransformerContext context, CancellationToken cancellationToken)
    {
        SetResponseExample(
            operation,
            "200",
            Json,
            """
            {
              "from": "2026-12-03",
              "to": "2026-12-03",
              "days": [
                { "day": "2026-12-03", "severity": "low", "raised": 0, "acknowledged": 0, "escalated": 0, "resolved": 0 },
                { "day": "2026-12-03", "severity": "medium", "raised": 2, "acknowledged": 1, "escalated": 0, "resolved": 1 },
                { "day": "2026-12-03", "severity": "high", "raised": 1, "acknowledged": 1, "escalated": 0, "resolved": 0 },
                { "day": "2026-12-03", "severity": "critical", "raised": 1, "acknowledged": 1, "escalated": 1, "resolved": 1 }
              ]
            }
            """);
        SetResponseExample(operation, "400", ProblemJson, ValidationProblem("from", "The from day must not be after the to day.", "/api/v1/insights/alert-stats"));
        return Task.CompletedTask;
    }

    /// <summary>The examples of <c>GET /api/v1/insights/task-sla</c>.</summary>
    public static Task GetTaskSla(OpenApiOperation operation, OpenApiOperationTransformerContext context, CancellationToken cancellationToken)
    {
        SetResponseExample(
            operation,
            "200",
            Json,
            """
            {
              "from": "2026-12-02",
              "to": "2026-12-03",
              "completedOnTime": 5,
              "completedLate": 1,
              "complianceRate": 0.8333333333333334,
              "days": [
                { "day": "2026-12-02", "completedOnTime": 2, "completedLate": 0 },
                { "day": "2026-12-03", "completedOnTime": 3, "completedLate": 1 }
              ]
            }
            """);
        SetResponseExample(operation, "400", ProblemJson, ValidationProblem("to", "The range must not be longer than 366 days.", "/api/v1/insights/task-sla"));
        return Task.CompletedTask;
    }

    /// <summary>The examples of <c>GET /api/v1/insights/workload</c>.</summary>
    public static Task GetWorkload(OpenApiOperation operation, OpenApiOperationTransformerContext context, CancellationToken cancellationToken)
    {
        SetResponseExample(
            operation,
            "200",
            Json,
            $$"""
            {
              "asOf": "{{AsOf}}",
              "items": [
                { "assigneeUserId": "6a1f2c3d-4e5f-4a6b-8c7d-9e0f1a2b3c4d", "openTasks": 5, "overdueTasks": 1 },
                { "assigneeUserId": "7b2a3d4e-5f6a-4b7c-9d8e-0f1a2b3c4d5e", "openTasks": 2, "overdueTasks": 0 },
                { "assigneeUserId": null, "openTasks": 3, "overdueTasks": 1 }
              ]
            }
            """);
        return Task.CompletedTask;
    }
}
