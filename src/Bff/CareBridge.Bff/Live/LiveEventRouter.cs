using System.Text.Json;
using System.Text.Json.Serialization;
using CareBridge.BuildingBlocks.Security;

namespace CareBridge.Bff.Live;

/// <summary>
/// Turns an integration event into the pushes of the live hub (#81): who receives it and with which payload. Pure: no
/// I/O, so the routing table is unit-tested on its own.
/// </summary>
/// <remarks>
/// <para>
/// The BFF reads only the fields it pushes (a tolerant reader): it may not reference the contexts' Contracts projects, and
/// a field added to an event must not break it. A body without one of those fields is malformed
/// (<see cref="JsonException"/>).
/// </para>
/// <list type="table">
/// <listheader><term>Event</term><description>Pushed to</description></listheader>
/// <item><term>alert raised, acknowledged, resolved, escalated</term><description><c>alertChanged</c> to the roles with <c>alerts.read</c></description></item>
/// <item><term>notification sent, channel InApp</term><description><c>notificationReceived</c> to the recipient (<c>user:&lt;sub&gt;</c>); e-mail is not pushed</description></item>
/// <item><term>task created, status changed</term><description><c>taskChanged</c> to the roles with <c>coordination.read</c></description></item>
/// <item><term>task assigned</term><description><c>taskChanged</c> to the roles with <c>coordination.read</c>, and with <c>assignedToYou</c> to the assignee (<c>user-id:&lt;id&gt;</c>)</description></item>
/// </list>
/// </remarks>
public static class LiveEventRouter
{
    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web)
    {
        NumberHandling = JsonNumberHandling.Strict,
        RespectNullableAnnotations = true,
        RespectRequiredConstructorParameters = true,
    };

    /// <summary>Routes one event.</summary>
    /// <param name="topic">The event's topic (<see cref="LiveEventTopics"/>).</param>
    /// <param name="body">The event, serialized as on the wire (camelCase JSON, enums as their names).</param>
    /// <returns>The pushes; none for a topic the BFF does not push, or a notification that is not in-app.</returns>
    /// <exception cref="JsonException">The body is not the event, or lacks a field the push needs.</exception>
    public static IReadOnlyList<LivePush> Route(string topic, BinaryData body)
    {
        ArgumentException.ThrowIfNullOrEmpty(topic);
        ArgumentNullException.ThrowIfNull(body);

        return topic switch
        {
            LiveEventTopics.AlertRaised => Alert("raised", body, withObservation: true),
            LiveEventTopics.AlertAcknowledged => Alert("acknowledged", body, withObservation: false),
            LiveEventTopics.AlertResolved => Alert("resolved", body, withObservation: false),
            LiveEventTopics.AlertEscalated => Alert("escalated", body, withObservation: false),
            LiveEventTopics.NotificationSent => Notification(body),
            LiveEventTopics.TaskCreated => TaskCreated(body),
            LiveEventTopics.TaskAssigned => TaskAssigned(body),
            LiveEventTopics.TaskStatusChanged => TaskStatusChanged(body),
            _ => [],
        };
    }

    private static List<LivePush> Alert(string change, BinaryData body, bool withObservation)
    {
        var alert = Read<AlertEvent>(body);
        var payload = new AlertChangedPush(
            change,
            alert.AlertId,
            alert.CaseId,
            ApiName(alert.Severity),
            withObservation ? alert.ObservationId : null);
        return [new LivePush(LiveGroups.WithPermission(Permissions.Alerts.Read), LiveMethods.AlertChanged, payload)];
    }

    private static List<LivePush> Notification(BinaryData body)
    {
        var notification = Read<NotificationEvent>(body);
        if (!string.Equals(notification.Channel, "InApp", StringComparison.Ordinal))
        {
            return [];
        }

        if (string.IsNullOrEmpty(notification.RecipientUserKey))
        {
            throw new JsonException("The notification has no recipient.");
        }

        var payload = new NotificationReceivedPush(notification.NotificationId, notification.AlertId, notification.CaseId);
        return [new LivePush([LiveGroups.User(notification.RecipientUserKey)], LiveMethods.NotificationReceived, payload)];
    }

    private static List<LivePush> TaskCreated(BinaryData body)
    {
        var task = Read<TaskCreatedEvent>(body);
        return [ToTaskReaders(new TaskChangedPush("created", task.TaskId, task.CaseId, Priority: ApiName(task.Priority)))];
    }

    private static List<LivePush> TaskAssigned(BinaryData body)
    {
        var task = Read<TaskAssignedEvent>(body);
        var payload = new TaskChangedPush("assigned", task.TaskId, task.CaseId, Priority: ApiName(task.Priority));
        return
        [
            ToTaskReaders(payload),
            new LivePush([LiveGroups.UserId(task.AssigneeUserId)], LiveMethods.TaskChanged, payload with { AssignedToYou = true }),
        ];
    }

    private static List<LivePush> TaskStatusChanged(BinaryData body)
    {
        var task = Read<TaskStatusChangedEvent>(body);
        return [ToTaskReaders(new TaskChangedPush("statusChanged", task.TaskId, task.CaseId, Status: ApiName(task.Status)))];
    }

    private static LivePush ToTaskReaders(TaskChangedPush payload) =>
        new(LiveGroups.WithPermission(Permissions.Coordination.Read), LiveMethods.TaskChanged, payload);

    private static T Read<T>(BinaryData body)
        where T : class =>
        body.ToObjectFromJson<T>(Json) ?? throw new JsonException($"The body is not a {typeof(T).Name}.");

    /// <summary>An enum member's name on the wire (<c>InProgress</c>) as the context APIs write it (<c>inProgress</c>).</summary>
    private static string ApiName(string value) => JsonNamingPolicy.CamelCase.ConvertName(value);

    // The fields the pushes need, by their wire names. Every other field of the event is ignored.
    private sealed record AlertEvent(Guid AlertId, Guid CaseId, string Severity, Guid? ObservationId = null);

    private sealed record NotificationEvent(Guid NotificationId, string Channel, string RecipientUserKey, Guid? AlertId = null, Guid? CaseId = null);

    private sealed record TaskCreatedEvent(Guid TaskId, Guid CaseId, string Priority);

    private sealed record TaskAssignedEvent(Guid TaskId, Guid CaseId, Guid AssigneeUserId, string Priority);

    private sealed record TaskStatusChangedEvent(Guid TaskId, Guid CaseId, string Status);
}
