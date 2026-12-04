using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using CareBridge.BuildingBlocks.Contracts;
using CareBridge.BuildingBlocks.Messaging.Outbox;
using CareBridge.BuildingBlocks.Testing.Auth;
using CareBridge.BuildingBlocks.Testing.Categories;
using CareBridge.BuildingBlocks.Testing.Waiting;
using Coordination.Contracts;
using Coordination.Integration.Tests.Infrastructure;

namespace Coordination.Integration.Tests.Messaging;

/// <summary>
/// The appointment's events end to end, through the outbox and Wolverine's durable scheduled messages to Service Bus:
/// <list type="bullet">
///   <item>a booked appointment that nobody completes is reported missed by its scheduled check, on the API's fake clock,
///   exactly once, and stays booked;</item>
///   <item>a completed appointment publishes <c>appointment-completed</c> with its milestone, which care-management consumes
///   (#79), after <c>appointment-booked</c> and the status changes, and never <c>appointment-missed</c>.</item>
/// </list>
/// The events carry no location and no user. Every identifier is synthetic.
/// </summary>
[Collection(CoordinationIntegrationTestGroup.Name)]
public sealed class AppointmentEventsTests(CoordinationIntegrationFixture fixture, ITestOutputHelper output)
{
    private const string Outbox = "select count(*) from wolverine.wolverine_outgoing_envelopes";

    private const string Location = "Synthetic Clinic, room 7";

    private static readonly TimeSpan Timeout = TimeSpan.FromSeconds(60);

    private static CancellationToken CancellationToken => TestContext.Current.CancellationToken;

    [IntegrationFact]
    public async Task BookedAppointment_NeverCompleted_IsReportedMissedByItsScheduledCheck_OnTheFakeClock()
    {
        using var cora = fixture.CreateClient(Personas.Cora);
        var caseId = Guid.CreateVersion7();
        var milestoneId = Guid.CreateVersion7();
        var start = fixture.Clock.GetUtcNow().AddSeconds(3);
        var proposed = await CreateAsync(cora, caseId, start, "labWork", milestoneId);
        var booked = await CommandAsync(cora, proposed, "book");
        var missedAfter = booked.GetProperty("missedAfter").GetDateTimeOffset();
        missedAfter.ShouldBe(booked.GetProperty("scheduledAt").GetDateTimeOffset() + CoordinationIntegrationFixture.MissedGracePeriod);

        // The check is a durable scheduled message that Wolverine delivers at missedAfter. When it runs, the API's clock is
        // ten minutes ahead: the appointment is missed as of that clock, not the wall clock.
        var checkedAt = fixture.Clock.Advance(TimeSpan.FromMinutes(10));

        var message = await fixture.ReadTapAsync(CoordinationIntegrationFixture.AppointmentMissedTopic, proposed, Timeout);

        message.Subject.ShouldBe("carebridge.coordination.appointment-missed.v1");
        message.ApplicationProperties[CloudEventProperties.DataVersion].ShouldBe("1");
        var missed = Read<AppointmentMissed>(message.Body.ToString());
        missed.ShouldSatisfyAllConditions(
            () => missed.AppointmentId.ShouldBe(proposed),
            () => missed.CaseId.ShouldBe(caseId),
            () => missed.AppointmentType.ShouldBe(AppointmentType.LabWork),
            () => missed.ScheduledAt.ShouldBe(booked.GetProperty("scheduledAt").GetDateTimeOffset()),
            () => missed.ReasonCode.ShouldBe("not-completed"),
            () => missed.MilestoneId.ShouldBe(milestoneId),
            () => missed.MissedAt.ShouldBeGreaterThanOrEqualTo(checkedAt.AddSeconds(-1), "the API's clock decides"),
            () => missed.MissedAt.ShouldBeGreaterThan(missedAfter.AddMinutes(9)));
        message.Body.ToString().ShouldNotContain(Location, Case.Insensitive, "the location never leaves the context");

        var stored = await GetAsync(cora, proposed);
        stored.GetProperty("status").GetString().ShouldBe("booked", "the check never marks a no-show");
        stored.GetProperty("missedReason").GetString().ShouldBe("notCompleted");
        stored.GetProperty("overdue").GetBoolean().ShouldBeTrue();
        (await fixture.CountTapAsync(CoordinationIntegrationFixture.AppointmentMissedTopic, proposed, TimeSpan.FromSeconds(5)))
            .ShouldBe(0, "the check reports a miss once");
        (await CoordinationIntegrationFixture.ScalarAsync(
            fixture.Database,
            $"select count(*) from wolverine.wolverine_incoming_envelopes where status = 'Scheduled' and position(convert_to('{proposed}', 'UTF8') in body) > 0"))
            .ShouldBe(0, "the check ran and was not rescheduled");
        output.WriteLine($"Appointment {proposed}: missed after {missedAfter:O}, reported at {missed.MissedAt:O} as message {message.MessageId}.");
    }

    [IntegrationFact]
    public async Task CompletedAppointment_PublishesBookedStatusChangesAndCompleted_WithTheMilestone_ThroughTheOutbox()
    {
        using var cora = fixture.CreateClient(Personas.Cora);
        var caseId = Guid.CreateVersion7();
        var milestoneId = Guid.CreateVersion7();
        var start = new DateTimeOffset(DateTime.UtcNow.Date, TimeSpan.Zero).AddDays(5).AddHours(10);
        var proposed = await CreateAsync(cora, caseId, start, "followUp", milestoneId);

        var booked = await CommandAsync(cora, proposed, "book");
        var completed = await CommandAsync(cora, proposed, "complete");

        var bookedMessage = await fixture.ReadTapAsync(CoordinationIntegrationFixture.AppointmentBookedTopic, proposed, Timeout);
        bookedMessage.Subject.ShouldBe("carebridge.coordination.appointment-booked.v1");
        Read<AppointmentBooked>(bookedMessage.Body.ToString()).ShouldBe(new AppointmentBooked(
            proposed, caseId, AppointmentType.FollowUp, start, 30, booked.GetProperty("bookedAt").GetDateTimeOffset(), milestoneId));

        var changes = (await fixture.ReadTapAsync(CoordinationIntegrationFixture.AppointmentStatusChangedTopic, proposed, 2, Timeout))
            .Select(change => Read<AppointmentStatusChanged>(change.Body.ToString()));
        changes.Select(change => (change.PreviousStatus, change.Status)).ShouldBe(
            [(AppointmentStatus.Proposed, AppointmentStatus.Booked), (AppointmentStatus.Booked, AppointmentStatus.Completed)],
            ignoreOrder: true);

        var message = await fixture.ReadTapAsync(CoordinationIntegrationFixture.AppointmentCompletedTopic, proposed, Timeout);
        message.Subject.ShouldBe("carebridge.coordination.appointment-completed.v1");
        message.ApplicationProperties[CloudEventProperties.DataVersion].ShouldBe("1");
        Read<AppointmentCompleted>(message.Body.ToString()).ShouldBe(new AppointmentCompleted(
            proposed, caseId, AppointmentType.FollowUp, completed.GetProperty("completedAt").GetDateTimeOffset(), milestoneId));
        message.Body.ToString().ShouldNotContain(Personas.Cora.Subject, Case.Insensitive, "appointment events carry no user");
        message.Body.ToString().ShouldNotContain(Location, Case.Insensitive);

        await Eventually.UntilAsync(
            async _ => await CoordinationIntegrationFixture.ScalarAsync(fixture.Database, Outbox) == 0,
            Timeout,
            "the outbox drains",
            cancellationToken: CancellationToken);
        output.WriteLine($"Appointment {proposed}: {message.Subject} delivered as message {message.MessageId}; outbox drained.");
    }

    private static T Read<T>(string json)
        where T : class => JsonSerializer.Deserialize<T>(json, IntegrationEventJson.Options).ShouldNotBeNull();

    private static async Task<Guid> CreateAsync(HttpClient client, Guid caseId, DateTimeOffset start, string type, Guid milestoneId)
    {
        using var request = new HttpRequestMessage(HttpMethod.Post, "/api/v1/appointments")
        {
            Content = JsonContent.Create(new { caseId, type, scheduledAt = start, durationMinutes = 30, location = Location, milestoneId }),
        };
        request.Headers.Add("Idempotency-Key", Guid.NewGuid().ToString("N"));

        using var response = await client.SendAsync(request, CancellationToken);

        var body = await response.Content.ReadAsStringAsync(CancellationToken);
        response.StatusCode.ShouldBe(HttpStatusCode.Created, body);
        return JsonElement.Parse(body).GetProperty("id").GetGuid();
    }

    private static async Task<JsonElement> GetAsync(HttpClient client, Guid id) =>
        JsonElement.Parse(await client.GetStringAsync($"/api/v1/appointments/{id}", CancellationToken));

    private static async Task<JsonElement> CommandAsync(HttpClient client, Guid id, string method)
    {
        var etag = (await GetAsync(client, id)).GetProperty("etag").GetString()!;
        using var request = new HttpRequestMessage(HttpMethod.Post, $"/api/v1/appointments/{id}:{method}");
        request.Headers.TryAddWithoutValidation("If-Match", etag);

        using var response = await client.SendAsync(request, CancellationToken);

        var body = await response.Content.ReadAsStringAsync(CancellationToken);
        response.StatusCode.ShouldBe(HttpStatusCode.OK, body);
        return JsonElement.Parse(body);
    }
}
