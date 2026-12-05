using System.Text.Json.Nodes;
using Microsoft.AspNetCore.OpenApi;
using Microsoft.OpenApi;
using static Notifications.Api.Features.Shared.OpenApiExamples;

namespace Notifications.Api.Features.Shared;

/// <summary>
/// The examples of the inbox operations in the OpenAPI document: synthetic ids, the Critical alert of the demo and a
/// missed follow-up visit.
/// </summary>
internal static class NotificationsApiExamples
{
    private const string NotificationId = "019a8f3e-6b2c-7d41-9e0a-3c5b7d9f1a24";

    private const string NotificationPath = $"/api/v1/notifications/{NotificationId}";

    private const string CriticalAlert =
        """
        {
          "id": "019a8f3e-6b2c-7d41-9e0a-3c5b7d9f1a24",
          "kind": "alertRaised",
          "alertId": "019a8f3e-5f10-7c22-8b11-2a4c6e8f0b13",
          "appointmentId": null,
          "caseId": "019a8f3d-1e2f-7a30-9c4d-5e6f7a8b9c0d",
          "severity": "critical",
          "alertType": "threshold",
          "subject": "[CareBridge] Critical alert on case 019a8f3d-1e2f-7a30-9c4d-5e6f7a8b9c0d",
          "body": "Critical threshold alert raised for case 019a8f3d-1e2f-7a30-9c4d-5e6f7a8b9c0d at 2026-12-01 08:01 UTC. Rule threshold.oxygen-saturation. Open the alerts of the case to triage it.",
          "link": "/alerts?caseId=019a8f3d-1e2f-7a30-9c4d-5e6f7a8b9c0d",
          "createdAt": "2026-12-01T08:01:05.120318+00:00",
          "readAt": null,
          "isRead": false
        }
        """;

    private const string MissedAppointment =
        """
        {
          "id": "019a9a41-0c3d-7e52-8f1a-4b6c8d0e2f35",
          "kind": "appointmentMissed",
          "alertId": null,
          "appointmentId": "019a9a12-7d4e-7f63-9a2b-5c7d9e1f3a46",
          "caseId": "019a8f3d-1e2f-7a30-9c4d-5e6f7a8b9c0d",
          "severity": null,
          "alertType": null,
          "subject": "[CareBridge] Missed follow-up visit on case 019a8f3d-1e2f-7a30-9c4d-5e6f7a8b9c0d",
          "body": "Follow-up visit scheduled for 2026-11-30 14:00 UTC missed for case 019a8f3d-1e2f-7a30-9c4d-5e6f7a8b9c0d: the patient did not come. Open the appointments of the case to follow up.",
          "link": "/cases/019a8f3d-1e2f-7a30-9c4d-5e6f7a8b9c0d?tab=appointments",
          "createdAt": "2026-11-30T14:20:11.408271+00:00",
          "readAt": null,
          "isRead": false
        }
        """;

    /// <summary>The examples of <c>GET /api/v1/notifications</c>.</summary>
    public static Task ListNotifications(OpenApiOperation operation, OpenApiOperationTransformerContext context, CancellationToken cancellationToken)
    {
        var page = new JsonObject
        {
            ["items"] = new JsonArray(JsonNode.Parse(CriticalAlert), JsonNode.Parse(MissedAppointment)),
            ["nextCursor"] = "CfDJ8Example-cursor",
            ["hasMore"] = true,
        };
        SetResponseExample(operation, "200", Json, page.ToJsonString());
        SetResponseExample(operation, "400", ProblemJson, ValidationProblem("pageSize", "The page size must be between 1 and 100.", "/api/v1/notifications"));
        return Task.CompletedTask;
    }

    /// <summary>The examples of <c>GET /api/v1/notifications/{id}</c>.</summary>
    public static Task GetNotification(OpenApiOperation operation, OpenApiOperationTransformerContext context, CancellationToken cancellationToken)
    {
        SetResponseExample(operation, "200", Json, CriticalAlert);
        SetResponseExample(operation, "404", ProblemJson, Problem(404, "Not Found", Inbox.NotFound(Guid.Parse(NotificationId)), NotificationPath));
        return Task.CompletedTask;
    }

    /// <summary>The examples of <c>POST /api/v1/notifications/{id}:markRead</c>.</summary>
    public static Task MarkNotificationRead(OpenApiOperation operation, OpenApiOperationTransformerContext context, CancellationToken cancellationToken)
    {
        var read = JsonNode.Parse(CriticalAlert)!;
        read["readAt"] = "2026-12-01T08:03:41.902114+00:00";
        read["isRead"] = true;
        SetResponseExample(operation, "200", Json, read.ToJsonString());
        SetResponseExample(operation, "404", ProblemJson, Problem(404, "Not Found", Inbox.NotFound(Guid.Parse(NotificationId)), NotificationPath + ":markRead"));
        return Task.CompletedTask;
    }

    /// <summary>The examples of <c>GET /api/v1/notifications:countUnread</c>.</summary>
    public static Task CountUnreadNotifications(OpenApiOperation operation, OpenApiOperationTransformerContext context, CancellationToken cancellationToken)
    {
        SetResponseExample(operation, "200", Json, """{ "unreadCount": 3 }""");
        return Task.CompletedTask;
    }

    /// <summary>The examples of <c>POST /api/v1/notifications:markAllRead</c>.</summary>
    public static Task MarkAllNotificationsRead(OpenApiOperation operation, OpenApiOperationTransformerContext context, CancellationToken cancellationToken)
    {
        SetResponseExample(operation, "200", Json, """{ "markedCount": 3 }""");
        return Task.CompletedTask;
    }
}
