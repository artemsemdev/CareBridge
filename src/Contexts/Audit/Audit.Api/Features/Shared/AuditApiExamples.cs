using System.Text.Json.Nodes;
using Audit.Api.Features.ExportAuditRecords;
using Audit.Api.Features.GetAuditRecord;
using Microsoft.AspNetCore.OpenApi;
using Microsoft.OpenApi;
using static Audit.Api.Features.Shared.OpenApiExamples;

namespace Audit.Api.Features.Shared;

/// <summary>The examples of the audit operations in the OpenAPI document: synthetic ids, the Critical alert of the demo.</summary>
internal static class AuditApiExamples
{
    private const string RecordId = "019a8f3e-7c40-7e52-8f1b-4d6e8a0c2e35";

    private const string CaseId = "019a8f3d-1e2f-7a30-9c4d-5e6f7a8b9c0d";

    private const string PreviousHash = "5f2b1c0e9d8a7b6c5d4e3f2a1b0c9d8e7f6a5b4c3d2e1f0a9b8c7d6e5f4a3b2c";

    private const string Hash = "a3c9e0f1b2d34c5e6f7a8b9c0d1e2f3a4b5c6d7e8f9a0b1c2d3e4f5a6b7c8d9e";

    private const string Summary =
        """
        {
          "id": "019a8f3e-7c40-7e52-8f1b-4d6e8a0c2e35",
          "sequence": 17,
          "eventId": "019a8f3e-5f10-7c22-8b11-2a4c6e8f0b14",
          "eventType": "carebridge.monitoring.alert-raised",
          "eventVersion": 1,
          "source": "monitoring",
          "occurredAt": "2026-12-01T08:01:05.104211+00:00",
          "recordedAt": "2026-12-01T08:01:05.233907+00:00",
          "subjectType": "alert",
          "subjectId": "019a8f3e-5f10-7c22-8b11-2a4c6e8f0b13",
          "caseId": "019a8f3d-1e2f-7a30-9c4d-5e6f7a8b9c0d",
          "actorId": null,
          "traceId": "4bf92f3577b34da6a3ce929d0e0e4736"
        }
        """;

    /// <summary>The examples of <c>GET /api/v1/audit-records</c>.</summary>
    public static Task ListAuditRecords(OpenApiOperation operation, OpenApiOperationTransformerContext context, CancellationToken cancellationToken)
    {
        var page = new JsonObject
        {
            ["items"] = new JsonArray(JsonNode.Parse(Summary)),
            ["nextCursor"] = "CfDJ8Example-cursor",
            ["hasMore"] = true,
        };
        SetResponseExample(operation, "200", Json, page.ToJsonString());
        SetResponseExample(operation, "400", ProblemJson, ValidationProblem("eventType", "The eventType must be a contract type name: carebridge.<context>.<event>.", "/api/v1/audit-records"));
        return Task.CompletedTask;
    }

    /// <summary>The examples of <c>GET /api/v1/audit-records/{id}</c>.</summary>
    public static Task GetAuditRecord(OpenApiOperation operation, OpenApiOperationTransformerContext context, CancellationToken cancellationToken)
    {
        var record = JsonNode.Parse(Summary)!.AsObject();
        record["payload"] = new JsonObject
        {
            ["alertId"] = "019a8f3e-5f10-7c22-8b11-2a4c6e8f0b13",
            ["alertType"] = "threshold",
            ["caseId"] = CaseId,
            ["raisedAt"] = "2026-12-01T08:01:05.104211+00:00",
            ["ruleCode"] = "threshold.oxygen-saturation",
            ["severity"] = "critical",
        };
        record["hashVersion"] = 1;
        record["previousHash"] = PreviousHash;
        record["hash"] = Hash;
        SetResponseExample(operation, "200", Json, record.ToJsonString());
        SetResponseExample(operation, "404", ProblemJson, Problem(404, "Not Found", GetAuditRecordEndpoint.NotFound(Guid.Parse(RecordId)), $"/api/v1/audit-records/{RecordId}"));
        return Task.CompletedTask;
    }

    /// <summary>The examples of <c>GET /api/v1/audit-records:verify</c>.</summary>
    public static Task VerifyAuditChain(OpenApiOperation operation, OpenApiOperationTransformerContext context, CancellationToken cancellationToken)
    {
        var intact = new JsonObject
        {
            ["status"] = "intact",
            ["recordCount"] = 42,
            ["lastSequence"] = 42,
            ["lastHash"] = Hash,
            ["brokenAt"] = null,
            ["verifiedAt"] = "2026-12-01T09:00:00.512044+00:00",
        };
        SetResponseExample(operation, "200", Json, intact.ToJsonString());
        return Task.CompletedTask;
    }

    /// <summary>The examples of <c>GET /api/v1/audit-records:export</c>.</summary>
    public static Task ExportAuditRecords(OpenApiOperation operation, OpenApiOperationTransformerContext context, CancellationToken cancellationToken)
    {
        if (operation.Responses?.TryGetValue("200", out var response) is true
            && response.Content?.TryGetValue(ExportAuditRecordsEndpoint.CsvMediaType, out var mediaType) is true
            && mediaType is OpenApiMediaType csv)
        {
            csv.Example = JsonValue.Create(
                AuditCsv.Row(AuditCsv.Columns)
                + "17,019a8f3e-7c40-7e52-8f1b-4d6e8a0c2e35,019a8f3e-5f10-7c22-8b11-2a4c6e8f0b14,carebridge.monitoring.alert-raised,1,monitoring,"
                + "2026-12-01T08:01:05.104211Z,2026-12-01T08:01:05.233907Z,alert,019a8f3e-5f10-7c22-8b11-2a4c6e8f0b13,"
                + CaseId + ",,4bf92f3577b34da6a3ce929d0e0e4736,"
                + "\"{\"\"alertId\"\":\"\"019a8f3e-5f10-7c22-8b11-2a4c6e8f0b13\"\",\"\"severity\"\":\"\"critical\"\"}\","
                + "1," + PreviousHash + "," + Hash + "\r\n");
        }

        SetResponseExample(operation, "400", ProblemJson, ValidationProblem("caseId", "The caseId must not be empty.", "/api/v1/audit-records:export"));
        return Task.CompletedTask;
    }
}
