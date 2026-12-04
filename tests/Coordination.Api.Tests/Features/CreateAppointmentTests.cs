using System.Net;
using CareBridge.BuildingBlocks.Testing.Auth;
using CareBridge.BuildingBlocks.Testing.Categories;
using Coordination.Api.Features.Shared;
using Coordination.Api.Tests.Infrastructure;
using Coordination.Domain.Appointments;

namespace Coordination.Api.Tests.Features;

/// <summary><c>POST /api/v1/appointments</c>: a proposed appointment, validated by the domain, stored once per Idempotency-Key.</summary>
[Collection(CoordinationApiTestGroup.Name)]
public sealed class CreateAppointmentTests(CoordinationApiFactory factory)
{
    private static CancellationToken CancellationToken => TestContext.Current.CancellationToken;

    [IntegrationFact]
    public async Task Create_ValidAppointment_Returns201_WithLocationAndETag_Proposed()
    {
        using var client = factory.CreateClient(Personas.Cora);
        var caseId = Guid.CreateVersion7();
        var milestoneId = Guid.CreateVersion7();
        var start = AppointmentApi.InTwoDays;
        var before = DateTimeOffset.UtcNow;

        using var response = await AppointmentApi.PostAsync(client, AppointmentApi.NewAppointment(caseId, start, "labWork", milestoneId));

        response.StatusCode.ShouldBe(HttpStatusCode.Created, await response.Content.ReadAsStringAsync(CancellationToken));
        var appointment = await TaskApi.ReadAsync<AppointmentResponse>(response);
        response.Headers.Location.ShouldNotBeNull().ToString().ShouldBe($"/api/v1/appointments/{appointment.Id}");
        response.Headers.ETag.ShouldNotBeNull().ToString().ShouldBe(appointment.Etag);
        appointment.ShouldSatisfyAllConditions(
            () => appointment.CaseId.ShouldBe(caseId),
            () => appointment.Type.ShouldBe(AppointmentType.LabWork),
            () => appointment.Status.ShouldBe(AppointmentStatus.Proposed),
            () => appointment.ScheduledAt.ShouldBe(start),
            () => appointment.DurationMinutes.ShouldBe(30),
            () => appointment.Location.ShouldBe("Synthetic Clinic, room 3"),
            () => appointment.MilestoneId.ShouldBe(milestoneId),
            () => appointment.Overdue.ShouldBeFalse(),
            () => appointment.MissedAfter.ShouldBeNull(),
            () => appointment.BookedAt.ShouldBeNull(),
            () => appointment.ProposedAt.ShouldBeGreaterThanOrEqualTo(before.AddSeconds(-1)));
        (await AppointmentApi.GetAsync(client, appointment.Id)).ShouldBeEquivalentTo(appointment);
    }

    [IntegrationFact]
    public async Task Create_WithOnlyTheRequiredFields_UsesTheDefaults_AndPublishesNothing()
    {
        using var client = factory.CreateClient(Personas.Cora);
        var body = new { caseId = Guid.CreateVersion7(), type = "specialist", scheduledAt = AppointmentApi.InTwoDays };

        var (appointment, session) = await factory.TrackAsync(() => AppointmentApi.CreateAsync(client, body));

        appointment.DurationMinutes.ShouldBe(Appointment.DefaultDurationMinutes);
        appointment.Location.ShouldBeEmpty();
        appointment.MilestoneId.ShouldBeNull();
        session.SentEvents().ShouldBeEmpty("a proposal is a draft: nothing is published until it is booked");
    }

    [IntegrationFact]
    public async Task Create_SameKeyTwice_StoresOnceAndReplaysTheFirstResponse()
    {
        using var client = factory.CreateClient(Personas.Cora);
        var caseId = Guid.CreateVersion7();
        var key = TaskApi.NewKey();

        using var first = await AppointmentApi.PostAsync(client, AppointmentApi.NewAppointment(caseId), key);
        using var second = await AppointmentApi.PostAsync(client, AppointmentApi.NewAppointment(caseId), key);

        first.StatusCode.ShouldBe(HttpStatusCode.Created);
        second.StatusCode.ShouldBe(HttpStatusCode.Created);
        (await second.Content.ReadAsStringAsync(CancellationToken)).ShouldBe(await first.Content.ReadAsStringAsync(CancellationToken));
        second.Headers.ETag.ShouldBe(first.Headers.ETag);
        (await TaskApi.ScalarAsync(factory.Database, "select count(*) from appointments where case_id = @id", caseId)).ShouldBe(1L);
    }

    [IntegrationFact]
    public async Task Create_WithoutIdempotencyKey_Returns400AndStoresNothing()
    {
        using var client = factory.CreateClient(Personas.Cora);
        var caseId = Guid.CreateVersion7();

        using var response = await AppointmentApi.PostAsync(client, AppointmentApi.NewAppointment(caseId), idempotencyKey: string.Empty);

        (await TaskApi.ShouldBeProblemAsync(response, HttpStatusCode.BadRequest)).GetRawText().ShouldContain("Idempotency-Key");
        (await TaskApi.ScalarAsync(factory.Database, "select count(*) from appointments where case_id = @id", caseId)).ShouldBe(0L);
    }

    public static TheoryData<string, string> InvalidBodies => new()
    {
        { """{ "type": "followUp", "scheduledAt": "2099-01-01T00:00:00Z" }""", "caseId" },
        { """{ "caseId": "00000000-0000-0000-0000-000000000000", "type": "followUp", "scheduledAt": "{start}" }""", "caseId" },
        { """{ "caseId": "019ae0d4-5c6a-7b21-9d3e-4f5a6b7c8d90", "scheduledAt": "{start}" }""", "type" },
        { """{ "caseId": "019ae0d4-5c6a-7b21-9d3e-4f5a6b7c8d90", "type": "followUp" }""", "scheduledAt" },
        { """{ "caseId": "019ae0d4-5c6a-7b21-9d3e-4f5a6b7c8d90", "type": "followUp", "scheduledAt": "2020-01-01T00:00:00Z" }""", "scheduledAt" },
        { """{ "caseId": "019ae0d4-5c6a-7b21-9d3e-4f5a6b7c8d90", "type": "followUp", "scheduledAt": "2099-01-01T00:00:00Z" }""", "scheduledAt" },
        { """{ "caseId": "019ae0d4-5c6a-7b21-9d3e-4f5a6b7c8d90", "type": "followUp", "scheduledAt": "{start}", "durationMinutes": 4 }""", "durationMinutes" },
        { """{ "caseId": "019ae0d4-5c6a-7b21-9d3e-4f5a6b7c8d90", "type": "followUp", "scheduledAt": "{start}", "durationMinutes": 481 }""", "durationMinutes" },
        { """{ "caseId": "019ae0d4-5c6a-7b21-9d3e-4f5a6b7c8d90", "type": "followUp", "scheduledAt": "{start}", "location": "{long}" }""", "location" },
        { """{ "caseId": "019ae0d4-5c6a-7b21-9d3e-4f5a6b7c8d90", "type": "followUp", "scheduledAt": "{start}", "milestoneId": "00000000-0000-0000-0000-000000000000" }""", "milestoneId" },
    };

    [IntegrationTheory]
    [MemberData(nameof(InvalidBodies))]
    public async Task Create_InvalidBody_Returns400OnTheField(string template, string field)
    {
        using var client = factory.CreateClient(Personas.Cora);
        var json = template
            .Replace("{start}", AppointmentApi.InTwoDays.ToString("O"), StringComparison.Ordinal)
            .Replace("{long}", new string('x', Appointment.MaxLocationLength + 1), StringComparison.Ordinal);

        using var response = await AppointmentApi.PostJsonAsync(client, json);

        (await TaskApi.ShouldBeValidationProblemAsync(response)).Keys.ShouldContain(key => string.Equals(key, field, StringComparison.OrdinalIgnoreCase));
    }

    [IntegrationFact]
    public async Task Create_WithAnUnknownType_Returns400()
    {
        using var client = factory.CreateClient(Personas.Cora);

        using var response = await AppointmentApi.PostAsync(client, AppointmentApi.NewAppointment(Guid.CreateVersion7(), type: "surgery"));

        await TaskApi.ShouldBeProblemAsync(response, HttpStatusCode.BadRequest);
    }
}
