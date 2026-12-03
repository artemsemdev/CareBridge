using System.Text.Json.Nodes;
using Microsoft.AspNetCore.OpenApi;
using Microsoft.OpenApi;
using static CareManagement.Api.Features.Shared.OpenApiExamples;

namespace CareManagement.Api.Features.Shared;

/// <summary>
/// The examples of the care-plan endpoints in the OpenAPI document: a request and a response for each operation, and the
/// problems it answers on purpose. All data is synthetic (ADR-010), and the plan is the one of the case in
/// <see cref="CaseApiExamples"/>, a few days later. The SPA's generated MSW handlers answer with these examples
/// (docs/developer/api-conventions.md, section 6), so they are valid instances of their schemas.
/// </summary>
internal static class CarePlanApiExamples
{
    private const string CaseId = "019ae0d4-5c6a-7b21-9d3e-4f5a6b7c8d90";
    private const string MilestoneId = "019ae0d4-5c6a-7b21-9d3e-4f5a6b7c8d95";
    private const string PlanInstance = $"/api/v1/cases/{CaseId}/care-plan";

    // The heart-failure plan on 3 December: the 48-hour call was done, the medication review is due, the appointment
    // is pending.
    private const string ActivePlan = """
        {
          "id": "019ae0d4-5c6a-7b21-9d3e-4f5a6b7c8d91",
          "caseId": "019ae0d4-5c6a-7b21-9d3e-4f5a6b7c8d90",
          "templateCode": "heart-failure",
          "templateVersion": 1,
          "status": "active",
          "createdAt": "2026-11-29T09:15:00+00:00",
          "activatedAt": "2026-11-29T09:15:00+00:00",
          "endedAt": null,
          "cancellationReason": null,
          "progress": { "total": 3, "pending": 1, "due": 1, "completed": 1, "skipped": 0, "missed": 0 },
          "milestones": [
            {
              "id": "019ae0d4-5c6a-7b21-9d3e-4f5a6b7c8d92",
              "code": "follow-up-call-48h",
              "title": "Follow-up phone call within 48 hours of discharge",
              "kind": "phoneCall",
              "dueDate": "2026-11-30",
              "status": "completed",
              "becameDueAt": "2026-11-30T00:15:00+00:00",
              "resolvedAt": "2026-11-30T10:42:00+00:00",
              "completedBy": { "kind": "manual", "referenceId": null },
              "skipReason": null
            },
            {
              "id": "019ae0d4-5c6a-7b21-9d3e-4f5a6b7c8d95",
              "code": "medication-reconciliation",
              "title": "Medication reconciliation",
              "kind": "medicationReview",
              "dueDate": "2026-12-01",
              "status": "due",
              "becameDueAt": "2026-12-01T00:15:00+00:00",
              "resolvedAt": null,
              "completedBy": null,
              "skipReason": null
            },
            {
              "id": "019ae0d4-5c6a-7b21-9d3e-4f5a6b7c8d93",
              "code": "cardiology-follow-up",
              "title": "Cardiology or primary care follow-up appointment",
              "kind": "appointment",
              "dueDate": "2026-12-05",
              "status": "pending",
              "becameDueAt": null,
              "resolvedAt": null,
              "completedBy": null,
              "skipReason": null
            }
          ]
        }
        """;

    /// <summary>The examples of <c>GET /api/v1/cases/{id}/care-plan</c>.</summary>
    public static Task GetCarePlan(OpenApiOperation operation, OpenApiOperationTransformerContext context, CancellationToken cancellationToken)
    {
        SetResponseExample(operation, "200", Json, ActivePlan);
        SetResponseExample(operation, "404", ProblemJson, Problem(404, "Not Found", $"Case {CaseId} does not exist.", PlanInstance));
        return Task.CompletedTask;
    }

    /// <summary>The examples of <c>POST /api/v1/cases/{id}/care-plan/milestones/{milestoneId}:complete</c>.</summary>
    public static Task CompleteMilestone(OpenApiOperation operation, OpenApiOperationTransformerContext context, CancellationToken cancellationToken)
    {
        const string instance = $"{PlanInstance}/milestones/{MilestoneId}:complete";

        SetRequestExample(operation, """
            { "source": "manual" }
            """);
        SetResponseExample(operation, "200", Json, WithResolvedMilestone(
            completed: 2,
            skipped: 0,
            milestone =>
            {
                milestone["status"] = "completed";
                milestone["resolvedAt"] = "2026-12-03T14:05:00+00:00";
                milestone["completedBy"] = new JsonObject { ["kind"] = "manual", ["referenceId"] = null };
            }));
        SetResponseExample(operation, "400", ProblemJson, ValidationProblem(
            "referenceId", "A task or appointment completion needs the referenceId of that task or appointment.", instance));
        SetResponseExample(operation, "404", ProblemJson, Problem(404, "Not Found", $"Milestone {MilestoneId} does not exist.", instance));
        SetResponseExample(operation, "409", ProblemJson, Problem(
            409, "Conflict", $"Milestone {MilestoneId} is Missed; Complete is not allowed in that status.", instance));
        SetConcurrencyExamples(operation, instance);
        return Task.CompletedTask;
    }

    /// <summary>The examples of <c>POST /api/v1/cases/{id}/care-plan/milestones/{milestoneId}:skip</c>.</summary>
    public static Task SkipMilestone(OpenApiOperation operation, OpenApiOperationTransformerContext context, CancellationToken cancellationToken)
    {
        const string instance = $"{PlanInstance}/milestones/{MilestoneId}:skip";
        const string reason = "The patient's medications were reconciled at the cardiology clinic before discharge.";

        SetRequestExample(operation, $$"""
            { "reason": "{{reason}}" }
            """);
        SetResponseExample(operation, "200", Json, WithResolvedMilestone(
            completed: 1,
            skipped: 1,
            milestone =>
            {
                milestone["status"] = "skipped";
                milestone["resolvedAt"] = "2026-12-03T14:05:00+00:00";
                milestone["skipReason"] = reason;
            }));
        SetResponseExample(operation, "400", ProblemJson, ValidationProblem("reason", "A reason is required.", instance));
        SetResponseExample(operation, "404", ProblemJson, Problem(404, "Not Found", $"Milestone {MilestoneId} does not exist.", instance));
        SetResponseExample(operation, "409", ProblemJson, Problem(
            409, "Conflict", "CarePlan 019ae0d4-5c6a-7b21-9d3e-4f5a6b7c8d91 is Canceled; SkipMilestone is not allowed in that status.", instance));
        SetConcurrencyExamples(operation, instance);
        return Task.CompletedTask;
    }

    /// <summary>The plan after the due medication review was resolved.</summary>
    private static string WithResolvedMilestone(int completed, int skipped, Action<JsonObject> resolve)
    {
        var plan = JsonNode.Parse(ActivePlan)!.AsObject();
        plan["progress"] = new JsonObject
        {
            ["total"] = 3,
            ["pending"] = 1,
            ["due"] = 0,
            ["completed"] = completed,
            ["skipped"] = skipped,
            ["missed"] = 0,
        };
        resolve(plan["milestones"]![1]!.AsObject());
        return plan.ToJsonString();
    }

    private static void SetConcurrencyExamples(OpenApiOperation operation, string instance)
    {
        SetResponseExample(operation, "412", ProblemJson, Problem(
            412,
            "Precondition Failed",
            $"The care plan of case {CaseId} changed since the If-Match version was read. Read it again and repeat the change if it still applies.",
            instance));
        SetResponseExample(operation, "428", ProblemJson, Problem(
            428,
            "Precondition Required",
            "This request changes the resource, so it needs an If-Match header with the resource's current ETag. Read the resource first.",
            instance));
    }
}
