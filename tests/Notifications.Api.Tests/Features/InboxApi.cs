using System.Globalization;
using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using System.Text.Json.Serialization;
using CareBridge.BuildingBlocks.Api.Pagination;
using CareBridge.BuildingBlocks.Testing.Containers;
using Microsoft.Extensions.DependencyInjection;
using Notifications.Api.Features.Shared;
using Notifications.Api.Tests.Infrastructure;
using Npgsql;
using Wolverine;
using Alerts = Monitoring.Contracts;
using Appointments = Coordination.Contracts;

namespace Notifications.Api.Tests.Features;

/// <summary>Calls the inbox API and feeds the consumer, for the feature tests.</summary>
internal static class InboxApi
{
    /// <summary>The JSON options of the API: web defaults and enums as camelCase strings.</summary>
    public static JsonSerializerOptions Json { get; } = new(JsonSerializerDefaults.Web)
    {
        Converters = { new JsonStringEnumConverter(JsonNamingPolicy.CamelCase, allowIntegerValues: false) },
    };

    private static CancellationToken CancellationToken => TestContext.Current.CancellationToken;

    /// <summary>A synthetic alert-raised of a new case.</summary>
    /// <param name="severity">The severity.</param>
    /// <returns>The event.</returns>
    public static Alerts.AlertRaised Raised(Alerts.AlertSeverity severity) =>
        new(Guid.CreateVersion7(), Guid.CreateVersion7(), Alerts.AlertType.Threshold, severity, DateTimeOffset.UtcNow, RuleCode: "threshold.oxygen-saturation");

    /// <summary>A synthetic alert-escalated of a new case.</summary>
    /// <returns>The event.</returns>
    public static Alerts.AlertEscalated Escalated()
    {
        var raisedAt = DateTimeOffset.UtcNow.AddMinutes(-15);
        return new(Guid.CreateVersion7(), Guid.CreateVersion7(), Alerts.AlertType.Threshold, Alerts.AlertSeverity.Critical, raisedAt, raisedAt.AddMinutes(15), "threshold.oxygen-saturation");
    }

    /// <summary>A synthetic appointment-missed of a new case: a follow-up visit marked a no-show 20 minutes after its start.</summary>
    /// <returns>The event.</returns>
    public static Appointments.AppointmentMissed Missed()
    {
        var scheduledAt = DateTimeOffset.UtcNow.AddMinutes(-20);
        return new(Guid.CreateVersion7(), Guid.CreateVersion7(), Appointments.AppointmentType.FollowUp, scheduledAt, scheduledAt.AddMinutes(20), "no-show");
    }

    /// <summary>Hands an event to the API's Wolverine, as the Service Bus listener would, and waits for its handler.</summary>
    /// <param name="factory">The API.</param>
    /// <param name="message">The event.</param>
    /// <returns><see langword="true"/>, for <see cref="MessageTracking.TrackAsync{T}"/>.</returns>
    public static async Task<bool> InvokeAsync(NotificationsApiFactory factory, object message)
    {
        await using var scope = factory.Services.CreateAsyncScope();
        await scope.ServiceProvider.GetRequiredService<IMessageBus>().InvokeAsync(message, CancellationToken);
        return true;
    }

    public static async Task<PagedResponse<NotificationResponse>> ListAsync(HttpClient client, string query = "")
    {
        using var response = await client.GetAsync($"/api/v1/notifications{(query.Length > 0 ? "?" + query : string.Empty)}", CancellationToken);
        return await ReadAsync<PagedResponse<NotificationResponse>>(response);
    }

    /// <summary>The caller's in-app notifications of one case, newest first.</summary>
    public static async Task<IReadOnlyList<NotificationResponse>> OfCaseAsync(HttpClient client, Guid caseId)
    {
        var page = await ListAsync(client, "pageSize=100");
        return [.. page.Items.Where(notification => notification.CaseId == caseId)];
    }

    public static async Task<int> UnreadCountAsync(HttpClient client)
    {
        using var response = await client.GetAsync("/api/v1/notifications:countUnread", CancellationToken);
        return (await ReadAsync<UnreadCountResponse>(response)).UnreadCount;
    }

    public static async Task<HttpResponseMessage> MarkReadAsync(HttpClient client, Guid id) =>
        await client.PostAsync($"/api/v1/notifications/{id}:markRead", content: null, CancellationToken);

    public static async Task<int> MarkAllReadAsync(HttpClient client)
    {
        using var response = await client.PostAsync("/api/v1/notifications:markAllRead", content: null, CancellationToken);
        return (await ReadAsync<MarkAllReadResponse>(response)).MarkedCount;
    }

    public static async Task<T> ReadAsync<T>(HttpResponseMessage response)
        where T : class
    {
        ArgumentNullException.ThrowIfNull(response);
        response.StatusCode.ShouldBe(HttpStatusCode.OK, await response.Content.ReadAsStringAsync(CancellationToken));
        return (await response.Content.ReadFromJsonAsync<T>(Json, CancellationToken)).ShouldNotBeNull();
    }

    /// <summary>Runs a scalar query against the API's database.</summary>
    /// <param name="database">The database.</param>
    /// <param name="sql">The query, with an optional <c>@id</c> parameter.</param>
    /// <param name="id">The value of <c>@id</c>.</param>
    /// <returns>The value, as a long.</returns>
    public static async Task<long> ScalarAsync(PostgresDatabase database, string sql, Guid? id = null)
    {
        ArgumentNullException.ThrowIfNull(database);

        await using var connection = await database.OpenConnectionAsync(CancellationToken);
        await using var command = new NpgsqlCommand(sql, connection);
        if (id is { } value)
        {
            command.Parameters.AddWithValue("id", value);
        }

        return Convert.ToInt64(await command.ExecuteScalarAsync(CancellationToken), CultureInfo.InvariantCulture);
    }
}
