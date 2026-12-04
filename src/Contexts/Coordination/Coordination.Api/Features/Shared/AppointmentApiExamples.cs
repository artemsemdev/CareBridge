using System.Text.Json.Nodes;
using Microsoft.AspNetCore.OpenApi;
using Microsoft.OpenApi;
using static Coordination.Api.Features.Shared.OpenApiExamples;

namespace Coordination.Api.Features.Shared;

/// <summary>
/// The examples of the appointment endpoints in the OpenAPI document: a response for each operation, a request where there
/// is a body, and the problems it answers on purpose. All data is synthetic (ADR-010); the users are the synthetic
/// personas' subjects, the locations made up. They are valid instances of their schemas, so generated mock handlers can
/// answer with them (docs/developer/api-conventions.md, section 6).
/// </summary>
internal static class AppointmentApiExamples
{
    private const string AppointmentId = "019ae2c3-5d6e-7f80-9a1b-2c3d4e5f6b01";

    private const string AppointmentPath = "/api/v1/appointments/" + AppointmentId;

    private const string ProposedFollowUp = """
        {
          "id": "019ae2c3-5d6e-7f80-9a1b-2c3d4e5f6b01",
          "caseId": "019ae0d4-5c6a-7b21-9d3e-4f5a6b7c8d90",
          "type": "followUp",
          "status": "proposed",
          "scheduledAt": "2026-12-08T14:30:00+00:00",
          "durationMinutes": 30,
          "location": "Synthetic Cardiology Clinic, room 4",
          "milestoneId": "019ae0d4-6d7e-7f80-9a1b-2c3d4e5f6a71",
          "overdue": false,
          "missedAfter": null,
          "missedAt": null,
          "missedReason": null,
          "proposedAt": "2026-12-01T09:20:41.118306+00:00",
          "bookedAt": null,
          "bookedBy": null,
          "completedAt": null,
          "completedBy": null,
          "canceledAt": null,
          "canceledBy": null,
          "noShowAt": null,
          "noShowBy": null,
          "etag": "\"5210\""
        }
        """;

    private const string BookedLabWork = """
        {
          "id": "019ae2c3-5d6e-7f80-9a1b-2c3d4e5f6b02",
          "caseId": "019ae0d4-5c6a-7b21-9d3e-4f5a6b7c8d91",
          "type": "labWork",
          "status": "booked",
          "scheduledAt": "2026-12-09T08:00:00+00:00",
          "durationMinutes": 15,
          "location": "Synthetic Lab, ground floor",
          "milestoneId": null,
          "overdue": false,
          "missedAfter": "2026-12-09T12:00:00+00:00",
          "missedAt": null,
          "missedReason": null,
          "proposedAt": "2026-12-01T10:02:13.640217+00:00",
          "bookedAt": "2026-12-01T10:05:52.009481+00:00",
          "bookedBy": "synthetic-persona-cora",
          "completedAt": null,
          "completedBy": null,
          "canceledAt": null,
          "canceledBy": null,
          "noShowAt": null,
          "noShowBy": null,
          "etag": "\"5221\""
        }
        """;

    /// <summary>The examples of <c>GET /api/v1/appointments</c>.</summary>
    public static Task ListAppointments(OpenApiOperation operation, OpenApiOperationTransformerContext context, CancellationToken cancellationToken)
    {
        SetResponseExample(operation, "200", Json, new JsonObject
        {
            ["items"] = new JsonArray(JsonNode.Parse(ProposedFollowUp), JsonNode.Parse(BookedLabWork)),
            ["nextCursor"] = "CfDJ8Example-cursor",
            ["hasMore"] = true,
        }.ToJsonString());
        SetResponseExample(operation, "400", ProblemJson, ValidationProblem(
            "to", "The end of the range (to) must be after its start (from).", "/api/v1/appointments"));
        return Task.CompletedTask;
    }

    /// <summary>The examples of <c>GET /api/v1/appointments/{id}</c>.</summary>
    public static Task GetAppointment(OpenApiOperation operation, OpenApiOperationTransformerContext context, CancellationToken cancellationToken)
    {
        SetResponseExample(operation, "200", Json, ProposedFollowUp);
        SetResponseExample(operation, "404", ProblemJson, Problem(404, "Not Found", $"Appointment {AppointmentId} does not exist.", AppointmentPath));
        return Task.CompletedTask;
    }

    /// <summary>The examples of <c>POST /api/v1/appointments</c>.</summary>
    public static Task CreateAppointment(OpenApiOperation operation, OpenApiOperationTransformerContext context, CancellationToken cancellationToken)
    {
        SetRequestExample(operation, """
            {
              "caseId": "019ae0d4-5c6a-7b21-9d3e-4f5a6b7c8d90",
              "type": "followUp",
              "scheduledAt": "2026-12-08T14:30:00+00:00",
              "durationMinutes": 30,
              "location": "Synthetic Cardiology Clinic, room 4",
              "milestoneId": "019ae0d4-6d7e-7f80-9a1b-2c3d4e5f6a71"
            }
            """);
        SetResponseExample(operation, "201", Json, ProposedFollowUp);
        SetResponseExample(operation, "400", ProblemJson, ValidationProblem(
            "scheduledAt", "The appointment must start in the future.", "/api/v1/appointments"));
        return Task.CompletedTask;
    }

    /// <summary>The examples of <c>POST /api/v1/appointments/{id}:book</c>.</summary>
    public static Task BookAppointment(OpenApiOperation operation, OpenApiOperationTransformerContext context, CancellationToken cancellationToken)
    {
        var booked = JsonNode.Parse(ProposedFollowUp)!;
        booked["status"] = "booked";
        booked["missedAfter"] = "2026-12-08T18:30:00+00:00";
        booked["bookedAt"] = "2026-12-01T09:31:07.552090+00:00";
        booked["bookedBy"] = "synthetic-persona-cora";
        booked["etag"] = "\"5211\"";
        SetResponseExample(operation, "200", Json, booked.ToJsonString());
        SetCommandProblems(operation, ":book", "Appointment " + AppointmentId + " is Canceled; booking it is not allowed in that status.");
        return Task.CompletedTask;
    }

    /// <summary>The examples of <c>POST /api/v1/appointments/{id}:complete</c>.</summary>
    public static Task CompleteAppointment(OpenApiOperation operation, OpenApiOperationTransformerContext context, CancellationToken cancellationToken)
    {
        var completed = JsonNode.Parse(BookedLabWork)!;
        completed["status"] = "completed";
        completed["completedAt"] = "2026-12-09T09:12:40.207733+00:00";
        completed["completedBy"] = "synthetic-persona-cora";
        completed["etag"] = "\"5222\"";
        SetResponseExample(operation, "200", Json, completed.ToJsonString());
        SetCommandProblems(operation, ":complete", "Appointment " + AppointmentId + " is Proposed; completing it is not allowed in that status.");
        return Task.CompletedTask;
    }

    /// <summary>The examples of <c>POST /api/v1/appointments/{id}:cancel</c>.</summary>
    public static Task CancelAppointment(OpenApiOperation operation, OpenApiOperationTransformerContext context, CancellationToken cancellationToken)
    {
        var canceled = JsonNode.Parse(ProposedFollowUp)!;
        canceled["status"] = "canceled";
        canceled["canceledAt"] = "2026-12-02T11:45:03.301875+00:00";
        canceled["canceledBy"] = "synthetic-persona-cora";
        canceled["etag"] = "\"5212\"";
        SetResponseExample(operation, "200", Json, canceled.ToJsonString());
        SetCommandProblems(operation, ":cancel", "Appointment " + AppointmentId + " is Completed; canceling it is not allowed in that status.");
        return Task.CompletedTask;
    }

    /// <summary>The examples of <c>POST /api/v1/appointments/{id}:markNoShow</c>.</summary>
    public static Task MarkNoShowAppointment(OpenApiOperation operation, OpenApiOperationTransformerContext context, CancellationToken cancellationToken)
    {
        var noShow = JsonNode.Parse(BookedLabWork)!;
        noShow["status"] = "noShow";
        noShow["missedAt"] = "2026-12-09T08:40:18.774512+00:00";
        noShow["missedReason"] = "noShow";
        noShow["noShowAt"] = "2026-12-09T08:40:18.774512+00:00";
        noShow["noShowBy"] = "synthetic-persona-cora";
        noShow["etag"] = "\"5223\"";
        SetResponseExample(operation, "200", Json, noShow.ToJsonString());
        SetCommandProblems(operation, ":markNoShow", "Appointment " + AppointmentId + " is Proposed; marking it a no-show is not allowed in that status.");
        return Task.CompletedTask;
    }

    private static void SetCommandProblems(OpenApiOperation operation, string method, string conflict)
    {
        var instance = AppointmentPath + method;
        SetResponseExample(operation, "404", ProblemJson, Problem(404, "Not Found", $"Appointment {AppointmentId} does not exist.", instance));
        SetResponseExample(operation, "409", ProblemJson, Problem(409, "Conflict", conflict, instance));
        SetResponseExample(operation, "412", ProblemJson, Problem(
            412,
            "Precondition Failed",
            AppointmentCommandResponses.StaleDetail(new Guid(AppointmentId)),
            instance));
        SetResponseExample(operation, "428", ProblemJson, Problem(
            428,
            "Precondition Required",
            AppointmentCommandResponses.PreconditionRequiredDetail,
            instance));
    }
}
