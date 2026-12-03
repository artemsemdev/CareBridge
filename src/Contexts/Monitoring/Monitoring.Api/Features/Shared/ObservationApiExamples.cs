using System.Text.Json.Nodes;
using Microsoft.AspNetCore.OpenApi;
using Microsoft.OpenApi;
using static Monitoring.Api.Features.Shared.OpenApiExamples;

namespace Monitoring.Api.Features.Shared;

/// <summary>
/// The examples of the observation endpoints in the OpenAPI document: a request and a response for each operation, and
/// the problems it answers on purpose. All data is synthetic (ADR-010). The SPA's generated MSW handlers answer with these
/// examples (docs/developer/api-conventions.md, section 6), so they are valid instances of their schemas.
/// </summary>
internal static class ObservationApiExamples
{
    private const string HeartRateRequest = """
        {
          "caseId": "019ae0d4-5c6a-7b21-9d3e-4f5a6b7c8d90",
          "code": "8867-4",
          "value": 72,
          "unit": "/min",
          "effectiveAt": "2026-12-01T08:00:00+00:00",
          "source": "manual"
        }
        """;

    private const string HeartRate = """
        {
          "id": "019ad6f2-3c4d-7e5f-8a6b-7c8d9e0f1a20",
          "caseId": "019ae0d4-5c6a-7b21-9d3e-4f5a6b7c8d90",
          "code": "8867-4",
          "display": "Heart rate",
          "value": 72,
          "unit": "/min",
          "effectiveAt": "2026-12-01T08:00:00+00:00",
          "source": "manual",
          "recordedAt": "2026-12-01T08:02:11.482915+00:00"
        }
        """;

    private const string SystolicBloodPressure = """
        {
          "id": "019ad6f2-3c4d-7e5f-8a6b-7c8d9e0f1a21",
          "caseId": "019ae0d4-5c6a-7b21-9d3e-4f5a6b7c8d90",
          "code": "8480-6",
          "display": "Systolic blood pressure",
          "value": 128,
          "unit": "mm[Hg]",
          "effectiveAt": "2026-12-01T07:55:00+00:00",
          "source": "device",
          "recordedAt": "2026-12-01T07:55:03.104220+00:00"
        }
        """;

    private const string DiastolicBloodPressure = """
        {
          "id": "019ad6f2-3c4d-7e5f-8a6b-7c8d9e0f1a22",
          "caseId": "019ae0d4-5c6a-7b21-9d3e-4f5a6b7c8d90",
          "code": "8462-4",
          "display": "Diastolic blood pressure",
          "value": 82,
          "unit": "mm[Hg]",
          "effectiveAt": "2026-12-01T07:55:00+00:00",
          "source": "device",
          "recordedAt": "2026-12-01T07:55:03.104220+00:00"
        }
        """;

    /// <summary>The examples of <c>POST /api/v1/observations</c>.</summary>
    public static Task RecordObservation(OpenApiOperation operation, OpenApiOperationTransformerContext context, CancellationToken cancellationToken)
    {
        SetRequestExample(operation, HeartRateRequest);
        SetResponseExample(operation, "201", Json, HeartRate);
        SetResponseExample(operation, "400", ProblemJson, ValidationProblem(
            "value", "The value is not a plausible Heart rate: it must be from 20 to 300 /min.", "/api/v1/observations"));
        return Task.CompletedTask;
    }

    /// <summary>The examples of <c>POST /api/v1/observations:batch</c>.</summary>
    public static Task RecordObservationBatch(OpenApiOperation operation, OpenApiOperationTransformerContext context, CancellationToken cancellationToken)
    {
        SetRequestExample(operation, """
            {
              "items": [
                {
                  "caseId": "019ae0d4-5c6a-7b21-9d3e-4f5a6b7c8d90",
                  "code": "8480-6",
                  "value": 128,
                  "unit": "mm[Hg]",
                  "effectiveAt": "2026-12-01T07:55:00+00:00",
                  "source": "device"
                },
                {
                  "caseId": "019ae0d4-5c6a-7b21-9d3e-4f5a6b7c8d90",
                  "code": "8462-4",
                  "value": 82,
                  "unit": "mm[Hg]",
                  "effectiveAt": "2026-12-01T07:55:00+00:00",
                  "source": "device"
                }
              ]
            }
            """);
        SetResponseExample(operation, "200", Json, new JsonObject
        {
            ["items"] = new JsonArray(JsonNode.Parse(SystolicBloodPressure), JsonNode.Parse(DiastolicBloodPressure)),
        }.ToJsonString());
        SetResponseExample(operation, "400", ProblemJson, """
            {
              "type": "https://tools.ietf.org/html/rfc9110#section-15.5.1",
              "title": "One or more validation errors occurred.",
              "status": 400,
              "errors": {
                "items[0].unit": [ "Systolic blood pressure is recorded in mm[Hg] (UCUM, case-sensitive); convert the value first." ],
                "items[1].value": [ "The value is not a plausible Diastolic blood pressure: it must be from 20 to 200 mm[Hg]." ]
              },
              "instance": "/api/v1/observations:batch",
              "traceId": "4bf92f3577b34da6a3ce929d0e0e4736"
            }
            """);
        return Task.CompletedTask;
    }

    /// <summary>The examples of <c>GET /api/v1/observations/{id}</c>.</summary>
    public static Task GetObservation(OpenApiOperation operation, OpenApiOperationTransformerContext context, CancellationToken cancellationToken)
    {
        SetResponseExample(operation, "200", Json, HeartRate);
        SetResponseExample(operation, "404", ProblemJson, Problem(
            404,
            "Not Found",
            "Observation 019ad6f2-3c4d-7e5f-8a6b-7c8d9e0f1a20 does not exist.",
            "/api/v1/observations/019ad6f2-3c4d-7e5f-8a6b-7c8d9e0f1a20"));
        return Task.CompletedTask;
    }

    /// <summary>The examples of <c>GET /api/v1/cases/{caseId}/observations</c>.</summary>
    public static Task ListCaseObservations(OpenApiOperation operation, OpenApiOperationTransformerContext context, CancellationToken cancellationToken)
    {
        SetResponseExample(operation, "200", Json, new JsonObject
        {
            ["items"] = new JsonArray(JsonNode.Parse(HeartRate), JsonNode.Parse(SystolicBloodPressure), JsonNode.Parse(DiastolicBloodPressure)),
            ["nextCursor"] = "CfDJ8Example-cursor",
            ["hasMore"] = true,
        }.ToJsonString());
        SetResponseExample(operation, "400", ProblemJson, ValidationProblem(
            "code",
            "The observation code is not one the context records. Use a LOINC code: 8867-4, 8480-6, 8462-4, 59408-5, 29463-7, 2339-0, 8310-5.",
            "/api/v1/cases/019ae0d4-5c6a-7b21-9d3e-4f5a6b7c8d90/observations"));
        return Task.CompletedTask;
    }
}
