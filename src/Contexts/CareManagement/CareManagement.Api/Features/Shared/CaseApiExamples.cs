using System.Text.Json.Nodes;
using Microsoft.AspNetCore.OpenApi;
using Microsoft.OpenApi;

namespace CareManagement.Api.Features.Shared;

/// <summary>
/// The examples of the cases endpoints in the OpenAPI document: a request and a response for each operation, and the
/// problems it answers on purpose. All data is synthetic (ADR-010). The SPA's generated MSW handlers answer with these
/// examples (docs/developer/api-conventions.md, section 6), so they are valid instances of their schemas.
/// </summary>
internal static class CaseApiExamples
{
    private const string Json = "application/json";
    private const string ProblemJson = "application/problem+json";

    private const string ActiveCase = """
        {
          "id": "019ae0d4-5c6a-7b21-9d3e-4f5a6b7c8d90",
          "patientRef": "PT-000123",
          "primaryDiagnosis": "I50.9",
          "dischargeDate": "2026-11-28",
          "status": "active",
          "openedAt": "2026-11-29T09:15:00+00:00",
          "statusChangedAt": "2026-11-29T09:15:00+00:00",
          "holdReason": null,
          "outcome": null,
          "endedAt": null,
          "carePlan": {
            "id": "019ae0d4-5c6a-7b21-9d3e-4f5a6b7c8d91",
            "templateCode": "heart-failure",
            "templateVersion": 1,
            "status": "active",
            "activatedAt": "2026-11-29T09:15:00+00:00",
            "endedAt": null,
            "milestones": [
              {
                "id": "019ae0d4-5c6a-7b21-9d3e-4f5a6b7c8d92",
                "code": "follow-up-call-48h",
                "title": "Follow-up phone call within 48 hours of discharge",
                "kind": "phoneCall",
                "dueDate": "2026-11-30",
                "status": "pending"
              },
              {
                "id": "019ae0d4-5c6a-7b21-9d3e-4f5a6b7c8d93",
                "code": "cardiology-follow-up",
                "title": "Cardiology or primary care follow-up appointment",
                "kind": "appointment",
                "dueDate": "2026-12-05",
                "status": "pending"
              }
            ]
          }
        }
        """;

    /// <summary>The examples of <c>POST /api/v1/cases</c>.</summary>
    public static Task OpenCase(OpenApiOperation operation, OpenApiOperationTransformerContext context, CancellationToken cancellationToken)
    {
        SetRequestExample(operation, """
            { "patientRef": "PT-000123", "primaryDiagnosis": "I50.9", "dischargeDate": "2026-11-28" }
            """);
        SetResponseExample(operation, "201", Json, ActiveCase);
        SetResponseExample(operation, "400", ProblemJson, """
            {
              "type": "https://tools.ietf.org/html/rfc9110#section-15.5.1",
              "title": "One or more validation errors occurred.",
              "status": 400,
              "errors": { "patientRef": [ "A patient reference is PT- followed by 6 to 10 digits." ] },
              "instance": "/api/v1/cases",
              "traceId": "4bf92f3577b34da6a3ce929d0e0e4736"
            }
            """);
        return Task.CompletedTask;
    }

    /// <summary>The examples of <c>GET /api/v1/cases/{id}</c>.</summary>
    public static Task GetCase(OpenApiOperation operation, OpenApiOperationTransformerContext context, CancellationToken cancellationToken)
    {
        SetResponseExample(operation, "200", Json, ActiveCase);
        SetResponseExample(operation, "404", ProblemJson, Problem(404, "Not Found", "Case 019ae0d4-5c6a-7b21-9d3e-4f5a6b7c8d90 does not exist."));
        return Task.CompletedTask;
    }

    /// <summary>The examples of <c>GET /api/v1/cases</c>.</summary>
    public static Task ListCases(OpenApiOperation operation, OpenApiOperationTransformerContext context, CancellationToken cancellationToken)
    {
        SetResponseExample(operation, "200", Json, """
            {
              "items": [
                {
                  "id": "019ae0d4-5c6a-7b21-9d3e-4f5a6b7c8d90",
                  "patientRef": "PT-000123",
                  "primaryDiagnosis": "I50.9",
                  "dischargeDate": "2026-11-28",
                  "status": "active",
                  "statusChangedAt": "2026-11-29T09:15:00+00:00"
                },
                {
                  "id": "019adbb1-2f3e-7c44-8a1b-2c3d4e5f6a70",
                  "patientRef": "PT-000456",
                  "primaryDiagnosis": "J44.1",
                  "dischargeDate": "2026-11-20",
                  "status": "onHold",
                  "statusChangedAt": "2026-11-25T14:02:00+00:00"
                }
              ],
              "nextCursor": "CfDJ8Example-cursor",
              "hasMore": true
            }
            """);
        SetResponseExample(operation, "400", ProblemJson, """
            {
              "type": "https://tools.ietf.org/html/rfc9110#section-15.5.1",
              "title": "One or more validation errors occurred.",
              "status": 400,
              "errors": { "status": [ "A status is one of: open, active, onHold, closed, readmitted." ] },
              "instance": "/api/v1/cases",
              "traceId": "4bf92f3577b34da6a3ce929d0e0e4736"
            }
            """);
        return Task.CompletedTask;
    }

    /// <summary>The examples of <c>POST /api/v1/cases/{id}:transition</c>.</summary>
    public static Task TransitionCase(OpenApiOperation operation, OpenApiOperationTransformerContext context, CancellationToken cancellationToken)
    {
        const string instance = "/api/v1/cases/019ae0d4-5c6a-7b21-9d3e-4f5a6b7c8d90:transition";

        SetRequestExample(operation, """
            { "action": "putOnHold", "reason": "The patient is away until 12 December." }
            """);
        var onHold = JsonNode.Parse(ActiveCase)!.AsObject();
        onHold["status"] = "onHold";
        onHold["statusChangedAt"] = "2026-12-01T10:30:00+00:00";
        onHold["holdReason"] = "The patient is away until 12 December.";
        SetResponseExample(operation, "200", Json, onHold.ToJsonString());
        SetResponseExample(operation, "400", ProblemJson, """
            {
              "type": "https://tools.ietf.org/html/rfc9110#section-15.5.1",
              "title": "One or more validation errors occurred.",
              "status": 400,
              "errors": { "outcome": [ "Closing a case needs an outcome: goalsMet, patientDeclined, careTransferred, lostToFollowUp, administrativeClosure." ] },
              "instance": "/api/v1/cases/019ae0d4-5c6a-7b21-9d3e-4f5a6b7c8d90:transition",
              "traceId": "4bf92f3577b34da6a3ce929d0e0e4736"
            }
            """);
        SetResponseExample(operation, "404", ProblemJson, Problem(404, "Not Found", "Case 019ae0d4-5c6a-7b21-9d3e-4f5a6b7c8d90 does not exist.", instance));
        SetResponseExample(operation, "409", ProblemJson, Problem(
            409, "Conflict", "Case 019ae0d4-5c6a-7b21-9d3e-4f5a6b7c8d90 is Closed; Resume is not allowed in that status.", instance));
        SetResponseExample(operation, "412", ProblemJson, Problem(
            412,
            "Precondition Failed",
            "Case 019ae0d4-5c6a-7b21-9d3e-4f5a6b7c8d90 changed since the If-Match version was read. Read it again and repeat the change if it still applies.",
            instance));
        SetResponseExample(operation, "428", ProblemJson, Problem(
            428,
            "Precondition Required",
            "This request changes the resource, so it needs an If-Match header with the resource's current ETag. Read the resource first.",
            instance));
        return Task.CompletedTask;
    }

    private static string Problem(int status, string title, string detail, string instance = "/api/v1/cases/019ae0d4-5c6a-7b21-9d3e-4f5a6b7c8d90") =>
        new JsonObject
        {
            ["type"] = status switch
            {
                404 => "https://tools.ietf.org/html/rfc9110#section-15.5.5",
                409 => "https://tools.ietf.org/html/rfc9110#section-15.5.10",
                412 => "https://tools.ietf.org/html/rfc9110#section-15.5.13",
                _ => "https://tools.ietf.org/html/rfc6585#section-3",
            },
            ["title"] = title,
            ["status"] = status,
            ["detail"] = detail,
            ["instance"] = instance,
            ["traceId"] = "4bf92f3577b34da6a3ce929d0e0e4736",
        }.ToJsonString();

    private static void SetRequestExample(OpenApiOperation operation, string example)
    {
        if (operation.RequestBody?.Content?.TryGetValue(Json, out var mediaType) is true && mediaType is OpenApiMediaType body)
        {
            body.Example = JsonNode.Parse(example);
        }
    }

    private static void SetResponseExample(OpenApiOperation operation, string status, string contentType, string example)
    {
        if (operation.Responses?.TryGetValue(status, out var response) is true
            && response.Content?.TryGetValue(contentType, out var mediaType) is true
            && mediaType is OpenApiMediaType content)
        {
            content.Example = JsonNode.Parse(example);
        }
    }
}
