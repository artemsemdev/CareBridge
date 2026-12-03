using System.Text.Json.Nodes;
using Microsoft.AspNetCore.OpenApi;
using Microsoft.OpenApi;
using static Monitoring.Api.Features.Shared.OpenApiExamples;

namespace Monitoring.Api.Features.Shared;

/// <summary>
/// The examples of the alert endpoints in the OpenAPI document: a response for each operation, a request where there is
/// a body, and the problems it answers on purpose. All data is synthetic (ADR-010); the actors are the synthetic
/// personas' subjects. The SPA's generated MSW handlers answer with these examples (docs/developer/api-conventions.md,
/// section 6), so they are valid instances of their schemas.
/// </summary>
internal static class AlertApiExamples
{
    private const string AlertId = "019ae1a0-7b2c-7d3e-8f40-5a6b7c8d9e01";

    private const string AlertPath = "/api/v1/alerts/" + AlertId;

    private const string CriticalOxygen = """
        {
          "id": "019ae1a0-7b2c-7d3e-8f40-5a6b7c8d9e01",
          "caseId": "019ae0d4-5c6a-7b21-9d3e-4f5a6b7c8d90",
          "type": "threshold",
          "severity": "critical",
          "status": "open",
          "title": "Critical oxygen saturation",
          "description": "Oxygen saturation of 86 % is below 90 %.",
          "ruleId": "threshold.oxygen-saturation",
          "ruleVersion": 1,
          "observationCode": "59408-5",
          "observationId": "019ad6f2-3c4d-7e5f-8a6b-7c8d9e0f1a30",
          "observationIds": [ "019ad6f2-3c4d-7e5f-8a6b-7c8d9e0f1a30" ],
          "evidence": {
            "readings": [
              { "observationId": "019ad6f2-3c4d-7e5f-8a6b-7c8d9e0f1a30", "value": 86, "unit": "%", "effectiveAt": "2026-12-01T08:00:00+00:00" }
            ],
            "limit": 90,
            "change": null,
            "windowStart": null,
            "windowEnd": null
          },
          "milestoneId": null,
          "raisedAt": "2026-12-01T08:00:01.204518+00:00",
          "lastOccurredAt": "2026-12-01T08:00:01.204518+00:00",
          "repeatCount": 0,
          "acknowledgedAt": null,
          "acknowledgedBy": null,
          "resolvedAt": null,
          "resolvedBy": null,
          "resolutionNote": null,
          "escalatedAt": null,
          "escalationDueAt": "2026-12-01T08:15:01.204518+00:00",
          "etag": "\"4711\""
        }
        """;

    private const string WeightTrend = """
        {
          "id": "019ae1a0-7b2c-7d3e-8f40-5a6b7c8d9e02",
          "caseId": "019ae0d4-5c6a-7b21-9d3e-4f5a6b7c8d91",
          "type": "trend",
          "severity": "high",
          "status": "acknowledged",
          "title": "Weight gain of more than 2 kg in 48 hours",
          "description": "Body weight rose by 2.1 kg within 48 hours, more than 2 kg: from 81.4 kg on 2026-11-29 07:30 UTC to 83.5 kg on 2026-12-01 07:30 UTC.",
          "ruleId": "trend.weight-gain",
          "ruleVersion": 1,
          "observationCode": "29463-7",
          "observationId": "019ad6f2-3c4d-7e5f-8a6b-7c8d9e0f1a41",
          "observationIds": [ "019ad6f2-3c4d-7e5f-8a6b-7c8d9e0f1a41", "019ad6f2-3c4d-7e5f-8a6b-7c8d9e0f1a42" ],
          "evidence": {
            "readings": [
              { "observationId": "019ad6f2-3c4d-7e5f-8a6b-7c8d9e0f1a40", "value": 81.4, "unit": "kg", "effectiveAt": "2026-11-29T07:30:00+00:00" },
              { "observationId": "019ad6f2-3c4d-7e5f-8a6b-7c8d9e0f1a41", "value": 83.5, "unit": "kg", "effectiveAt": "2026-12-01T07:30:00+00:00" }
            ],
            "limit": 2,
            "change": 2.1,
            "windowStart": "2026-11-29T07:30:00+00:00",
            "windowEnd": "2026-12-01T07:30:00+00:00"
          },
          "milestoneId": null,
          "raisedAt": "2026-12-01T07:30:02.811034+00:00",
          "lastOccurredAt": "2026-12-01T19:30:01.952210+00:00",
          "repeatCount": 1,
          "acknowledgedAt": "2026-12-01T09:12:40.118302+00:00",
          "acknowledgedBy": "synthetic-persona-cora",
          "resolvedAt": null,
          "resolvedBy": null,
          "resolutionNote": null,
          "escalatedAt": null,
          "escalationDueAt": null,
          "etag": "\"4720\""
        }
        """;

    /// <summary>The examples of <c>GET /api/v1/alerts</c>.</summary>
    public static Task ListAlerts(OpenApiOperation operation, OpenApiOperationTransformerContext context, CancellationToken cancellationToken)
    {
        SetResponseExample(operation, "200", Json, new JsonObject
        {
            ["items"] = new JsonArray(JsonNode.Parse(CriticalOxygen), JsonNode.Parse(WeightTrend)),
            ["nextCursor"] = "CfDJ8Example-cursor",
            ["hasMore"] = true,
        }.ToJsonString());
        SetResponseExample(operation, "400", ProblemJson, ValidationProblem(
            "severity", "The severity must be one of: low, medium, high, critical.", "/api/v1/alerts"));
        return Task.CompletedTask;
    }

    /// <summary>The examples of <c>GET /api/v1/alerts/{id}</c>.</summary>
    public static Task GetAlert(OpenApiOperation operation, OpenApiOperationTransformerContext context, CancellationToken cancellationToken)
    {
        SetResponseExample(operation, "200", Json, CriticalOxygen);
        SetResponseExample(operation, "404", ProblemJson, Problem(404, "Not Found", $"Alert {AlertId} does not exist.", AlertPath));
        return Task.CompletedTask;
    }

    /// <summary>The examples of <c>POST /api/v1/alerts/{id}:acknowledge</c>.</summary>
    public static Task AcknowledgeAlert(OpenApiOperation operation, OpenApiOperationTransformerContext context, CancellationToken cancellationToken)
    {
        var acknowledged = JsonNode.Parse(CriticalOxygen)!;
        acknowledged["status"] = "acknowledged";
        acknowledged["acknowledgedAt"] = "2026-12-01T08:06:12.450128+00:00";
        acknowledged["acknowledgedBy"] = "synthetic-persona-cora";
        acknowledged["escalationDueAt"] = null;
        acknowledged["etag"] = "\"4712\"";
        SetResponseExample(operation, "200", Json, acknowledged.ToJsonString());
        SetCommandProblems(operation, AlertPath + ":acknowledge", "Alert " + AlertId + " is Acknowledged; acknowledging it is not allowed in that status.");
        return Task.CompletedTask;
    }

    /// <summary>The examples of <c>POST /api/v1/alerts/{id}:resolve</c>.</summary>
    public static Task ResolveAlert(OpenApiOperation operation, OpenApiOperationTransformerContext context, CancellationToken cancellationToken)
    {
        SetRequestExample(operation, """{ "note": "Called the patient; reading repeated at 95 %. Probe was loose." }""");
        var resolved = JsonNode.Parse(CriticalOxygen)!;
        resolved["status"] = "resolved";
        resolved["acknowledgedAt"] = "2026-12-01T08:06:12.450128+00:00";
        resolved["acknowledgedBy"] = "synthetic-persona-cora";
        resolved["resolvedAt"] = "2026-12-01T08:21:47.003911+00:00";
        resolved["resolvedBy"] = "synthetic-persona-dr-lee";
        resolved["resolutionNote"] = "Called the patient; reading repeated at 95 %. Probe was loose.";
        resolved["escalationDueAt"] = null;
        resolved["etag"] = "\"4713\"";
        SetResponseExample(operation, "200", Json, resolved.ToJsonString());
        SetResponseExample(operation, "400", ProblemJson, ValidationProblem("note", "A resolution note is required.", AlertPath + ":resolve"));
        SetCommandProblems(operation, AlertPath + ":resolve", "Alert " + AlertId + " is Resolved; resolving it is not allowed in that status.");
        return Task.CompletedTask;
    }

    /// <summary>The examples of <c>POST /api/v1/alerts:batchAcknowledge</c>.</summary>
    public static Task BatchAcknowledgeAlerts(OpenApiOperation operation, OpenApiOperationTransformerContext context, CancellationToken cancellationToken)
    {
        SetRequestExample(operation, """
            {
              "items": [
                { "id": "019ae1a0-7b2c-7d3e-8f40-5a6b7c8d9e01", "etag": "\"4711\"" },
                { "id": "019ae1a0-7b2c-7d3e-8f40-5a6b7c8d9e02", "etag": "\"4719\"" },
                { "id": "019ae1a0-7b2c-7d3e-8f40-5a6b7c8d9e03", "etag": "\"4730\"" }
              ]
            }
            """);
        var acknowledged = JsonNode.Parse(CriticalOxygen)!;
        acknowledged["status"] = "acknowledged";
        acknowledged["acknowledgedAt"] = "2026-12-01T08:06:12.450128+00:00";
        acknowledged["acknowledgedBy"] = "synthetic-persona-cora";
        acknowledged["escalationDueAt"] = null;
        acknowledged["etag"] = "\"4712\"";
        SetResponseExample(operation, "200", Json, new JsonObject
        {
            ["results"] = new JsonArray(
                new JsonObject
                {
                    ["id"] = "019ae1a0-7b2c-7d3e-8f40-5a6b7c8d9e01",
                    ["outcome"] = "acknowledged",
                    ["etag"] = "\"4712\"",
                    ["alert"] = acknowledged,
                    ["detail"] = null,
                },
                new JsonObject
                {
                    ["id"] = "019ae1a0-7b2c-7d3e-8f40-5a6b7c8d9e02",
                    ["outcome"] = "preconditionFailed",
                    ["etag"] = "\"4720\"",
                    ["alert"] = null,
                    ["detail"] = "Alert 019ae1a0-7b2c-7d3e-8f40-5a6b7c8d9e02 changed since it was read. Read it again and repeat the change if it still applies.",
                },
                new JsonObject
                {
                    ["id"] = "019ae1a0-7b2c-7d3e-8f40-5a6b7c8d9e03",
                    ["outcome"] = "conflict",
                    ["etag"] = "\"4730\"",
                    ["alert"] = null,
                    ["detail"] = "Alert 019ae1a0-7b2c-7d3e-8f40-5a6b7c8d9e03 is Resolved; acknowledging it is not allowed in that status.",
                }),
        }.ToJsonString());
        SetResponseExample(operation, "400", ProblemJson, ValidationProblem(
            "items[2].id", "The alert appears more than once in the batch.", "/api/v1/alerts:batchAcknowledge"));
        return Task.CompletedTask;
    }

    /// <summary>The examples of <c>GET /api/v1/alerts:summarize</c>.</summary>
    public static Task SummarizeAlerts(OpenApiOperation operation, OpenApiOperationTransformerContext context, CancellationToken cancellationToken)
    {
        SetResponseExample(operation, "200", Json, """
            {
              "open": { "low": 3, "medium": 5, "high": 2, "critical": 1, "total": 11 },
              "acknowledged": { "low": 0, "medium": 2, "high": 1, "critical": 0, "total": 3 },
              "escalated": 1
            }
            """);
        SetResponseExample(operation, "400", ProblemJson, ValidationProblem(
            "caseId", "The caseId must not be the empty GUID.", "/api/v1/alerts:summarize"));
        return Task.CompletedTask;
    }

    private static void SetCommandProblems(OpenApiOperation operation, string instance, string conflict)
    {
        SetResponseExample(operation, "404", ProblemJson, Problem(404, "Not Found", $"Alert {AlertId} does not exist.", instance));
        SetResponseExample(operation, "409", ProblemJson, Problem(409, "Conflict", conflict, instance));
        SetResponseExample(operation, "412", ProblemJson, Problem(
            412,
            "Precondition Failed",
            $"Alert {AlertId} changed since the If-Match version was read. Read it again and repeat the change if it still applies.",
            instance));
        SetResponseExample(operation, "428", ProblemJson, Problem(
            428,
            "Precondition Required",
            "Changing an alert needs an If-Match header with the alert's ETag.",
            instance));
    }
}
