using System.Globalization;
using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using System.Text.Json.Serialization;
using CareBridge.BuildingBlocks.Testing.Containers;
using Insights.Api.Infrastructure.Persistence;
using Insights.Api.Infrastructure.Projections;
using Insights.Api.Tests.Infrastructure;
using Insights.Domain.Projections;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Npgsql;
using Wolverine;
using Cm = CareManagement.Contracts;
using Co = Coordination.Contracts;
using Mo = Monitoring.Contracts;
using No = Notifications.Contracts;

namespace Insights.Api.Tests.Features;

/// <summary>Feeds the consumer, calls the insights API and builds the in-memory oracle, for the feature tests.</summary>
internal static class InsightsApi
{
    /// <summary>The JSON options of the API: web defaults and enums as camelCase strings.</summary>
    public static JsonSerializerOptions Json { get; } = new(JsonSerializerDefaults.Web)
    {
        Converters = { new JsonStringEnumConverter(JsonNamingPolicy.CamelCase, allowIntegerValues: false) },
    };

    private static CancellationToken CancellationToken => TestContext.Current.CancellationToken;

    /// <summary>Hands an event to the API's Wolverine, as the Service Bus listener would, and waits for its handler.</summary>
    /// <param name="factory">The API.</param>
    /// <param name="message">The event.</param>
    /// <returns>A task that completes when the event is handled.</returns>
    public static async Task InvokeAsync(InsightsApiFactory factory, object message)
    {
        await using var scope = factory.Services.CreateAsyncScope();
        await scope.ServiceProvider.GetRequiredService<IMessageBus>().InvokeAsync(message, CancellationToken);
    }

    /// <summary>Hands events to the API's Wolverine one after another.</summary>
    /// <param name="factory">The API.</param>
    /// <param name="messages">The events.</param>
    /// <returns>A task that completes when every event is handled.</returns>
    public static async Task InvokeAllAsync(InsightsApiFactory factory, IEnumerable<object> messages)
    {
        foreach (var message in messages)
        {
            await InvokeAsync(factory, message);
        }
    }

    /// <summary>Reads a <c>200</c> response's body.</summary>
    /// <typeparam name="T">The body type.</typeparam>
    /// <param name="client">The client.</param>
    /// <param name="path">The path and query.</param>
    /// <returns>The body.</returns>
    public static async Task<T> GetAsync<T>(HttpClient client, string path)
        where T : class
    {
        using var response = await client.GetAsync(path, CancellationToken);
        response.StatusCode.ShouldBe(HttpStatusCode.OK, await response.Content.ReadAsStringAsync(CancellationToken));
        return (await response.Content.ReadFromJsonAsync<T>(Json, CancellationToken)).ShouldNotBeNull();
    }

    /// <summary>
    /// The oracle: every archived event of the API's database applied to an in-memory <see cref="ProjectionState"/> with
    /// the Domain's merges, independently of the SQL the API runs.
    /// </summary>
    /// <param name="factory">The API.</param>
    /// <returns>The state.</returns>
    public static async Task<ProjectionState> OracleAsync(InsightsApiFactory factory)
    {
        await using var scope = factory.Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<InsightsDbContext>();
        var state = new ProjectionState();
        foreach (var record in await db.EventArchive.AsNoTracking().ToListAsync(CancellationToken))
        {
            state.Apply(ProjectionRebuilder.ToArchivedEvent(record));
        }

        return state;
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

    /// <summary>
    /// One event of each consumed type about one new case, at instants relative to now: the alert raised an hour ago and
    /// still open, a task overdue and one due later, a milestone missed, an appointment booked for tomorrow and one
    /// missed, and a readmission.
    /// </summary>
    /// <param name="now">The current time.</param>
    /// <returns>The case and its events, in the order they happened.</returns>
    public static (Guid CaseId, IReadOnlyList<object> Events) CaseHistory(DateTimeOffset now)
    {
        var caseId = Guid.CreateVersion7();
        var carePlanId = Guid.CreateVersion7();
        var completedMilestone = Guid.CreateVersion7();
        var skippedMilestone = Guid.CreateVersion7();
        var missedMilestone = Guid.CreateVersion7();
        var alertId = Guid.CreateVersion7();
        var resolvedAlertId = Guid.CreateVersion7();
        var overdueTask = Guid.CreateVersion7();
        var laterTask = Guid.CreateVersion7();
        var bookedAppointment = Guid.CreateVersion7();
        var missedAppointment = Guid.CreateVersion7();
        var discharged = DateOnly.FromDateTime(now.UtcDateTime).AddDays(-10);
        var opened = now.AddDays(-10);
        var coordinator = Guid.Parse("6a1f2c3d-4e5f-4a6b-8c7d-9e0f1a2b3c4d");
        object[] events =
        [
            new Cm.CaseOpened(caseId, discharged, opened),
            new Cm.CaseStatusChanged(caseId, Cm.CaseStatus.Active, Cm.CaseStatus.Open, opened.AddHours(1)),
            new Cm.CarePlanActivated(
                carePlanId,
                caseId,
                "post-discharge-chf",
                1,
                [
                    new Cm.PlannedMilestone(completedMilestone, "follow-up-call", Cm.MilestoneKind.PhoneCall, discharged.AddDays(2)),
                    new Cm.PlannedMilestone(skippedMilestone, "education", Cm.MilestoneKind.Education, discharged.AddDays(3)),
                    new Cm.PlannedMilestone(missedMilestone, "medication-review", Cm.MilestoneKind.MedicationReview, discharged.AddDays(5)),
                ],
                opened.AddHours(2)),
            new Cm.MilestoneCompleted(completedMilestone, carePlanId, caseId, "follow-up-call", Cm.MilestoneCompletionSource.Manual, opened.AddDays(2)),
            new Cm.MilestoneSkipped(skippedMilestone, carePlanId, caseId, "education", opened.AddDays(3)),
            new Cm.MilestoneMissed(missedMilestone, carePlanId, caseId, "medication-review", discharged.AddDays(5), opened.AddDays(6)),
            new Mo.ObservationRecorded(Guid.CreateVersion7(), caseId, "59408-5", now.AddHours(-2), now.AddHours(-2)),
            new Mo.AlertRaised(resolvedAlertId, caseId, Mo.AlertType.Threshold, Mo.AlertSeverity.Medium, now.AddDays(-2), "threshold.heart-rate", 1),
            new Mo.AlertAcknowledged(resolvedAlertId, caseId, Mo.AlertType.Threshold, Mo.AlertSeverity.Medium, now.AddDays(-2), now.AddDays(-2).AddMinutes(5), "threshold.heart-rate"),
            new Mo.AlertResolved(resolvedAlertId, caseId, Mo.AlertType.Threshold, Mo.AlertSeverity.Medium, now.AddDays(-2), now.AddDays(-2).AddHours(1), "threshold.heart-rate", AcknowledgedAt: now.AddDays(-2).AddMinutes(5)),
            new Mo.AlertRaised(alertId, caseId, Mo.AlertType.Threshold, Mo.AlertSeverity.Critical, now.AddHours(-1), "threshold.oxygen-saturation", 1),
            new Mo.AlertEscalated(alertId, caseId, Mo.AlertType.Threshold, Mo.AlertSeverity.Critical, now.AddHours(-1), now.AddMinutes(-45), "threshold.oxygen-saturation"),
            new No.NotificationSent(Guid.CreateVersion7(), No.NotificationChannel.Email, "synthetic-recipient", "alert-escalated", now.AddMinutes(-44), caseId, alertId),
            new Co.TaskCreated(overdueTask, caseId, "alert-follow-up", Co.TaskPriority.Urgent, now.AddMinutes(-30), now.AddHours(-1), alertId),
            new Co.TaskAssigned(overdueTask, caseId, coordinator, Co.TaskPriority.Urgent, now.AddMinutes(-30), now.AddMinutes(-55)),
            new Co.TaskStatusChanged(overdueTask, caseId, Co.CareTaskStatus.InProgress, Co.CareTaskStatus.Open, now.AddMinutes(-50)),
            new Co.TaskCreated(laterTask, caseId, "missed-milestone-follow-up", Co.TaskPriority.Medium, now.AddDays(2), opened.AddDays(6), MilestoneId: missedMilestone),
            new Co.TaskCompleted(Guid.CreateVersion7(), caseId, coordinator, now.AddDays(-1)),
            new Co.AppointmentBooked(bookedAppointment, caseId, Co.AppointmentType.FollowUp, now.AddDays(1), 30, now.AddDays(-1)),
            new Co.AppointmentBooked(missedAppointment, caseId, Co.AppointmentType.LabWork, now.AddDays(-3), 20, now.AddDays(-5)),
            new Co.AppointmentStatusChanged(missedAppointment, caseId, Co.AppointmentStatus.NoShow, Co.AppointmentStatus.Booked, now.AddDays(-3).AddMinutes(15)),
            new Co.AppointmentMissed(missedAppointment, caseId, Co.AppointmentType.LabWork, now.AddDays(-3), now.AddDays(-3).AddMinutes(15), "no-show"),
            new Co.AppointmentCompleted(Guid.CreateVersion7(), caseId, Co.AppointmentType.Specialist, now.AddDays(-4)),
        ];
        return (caseId, events);
    }
}
