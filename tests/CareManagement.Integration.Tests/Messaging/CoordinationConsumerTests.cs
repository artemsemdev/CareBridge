using System.Diagnostics;
using System.Net;
using System.Net.Http.Json;
using CareBridge.BuildingBlocks.Messaging.Outbox;
using CareBridge.BuildingBlocks.Testing.Auth;
using CareBridge.BuildingBlocks.Testing.Categories;
using CareBridge.BuildingBlocks.Testing.Waiting;
using CareManagement.Contracts;
using CareManagement.Integration.Tests.Infrastructure;
using Coordination.Contracts;

namespace CareManagement.Integration.Tests.Messaging;

/// <summary>
/// Coordination's <see cref="TaskCompleted"/> and <see cref="AppointmentCompleted"/> put on their topics as coordination
/// will publish them (#65) and consumed by care-management through its subscription and the durable inbox: the milestone
/// is completed and <see cref="MilestoneCompleted"/> leaves through the outbox in the same trace; a redelivered message
/// is handled once; a second event for a completed milestone and an event for an unknown milestone are dropped without a
/// change, an event or a dead letter.
/// </summary>
[Collection(CareManagementIntegrationTestGroup.Name)]
public sealed class CoordinationConsumerTests(CareManagementIntegrationFixture fixture)
{
    private const string Call = "follow-up-call-48h";
    private const string Cardiology = "cardiology-follow-up";

    private static readonly ActivitySource Source = new("CareManagement.Integration.Tests.Coordination");

    private static CancellationToken CancellationToken => TestContext.Current.CancellationToken;

    [IntegrationFact]
    public async Task TaskCompleted_CompletesTheMilestone_AndPublishesMilestoneCompleted_InTheProducersTrace()
    {
        using var listener = ListenToAll();
        var (caseId, activated) = await OpenCaseAsync("PT-700201");
        var call = activated.Milestones.Single(m => m.MilestoneCode == Call);
        var taskId = Guid.CreateVersion7();

        using var producer = Source.StartActivity("coordination publishes task-completed", ActivityKind.Producer).ShouldNotBeNull();
        await fixture.SendAsync(new TaskCompleted(taskId, caseId, Guid.CreateVersion7(), DateTimeOffset.UtcNow, MilestoneId: call.MilestoneId), traceParent: producer.Id);

        var (message, completed) = await fixture.ReadAsync<MilestoneCompleted>(e => e.MilestoneId == call.MilestoneId);
        (completed.Source, completed.TaskId, completed.CaseId, completed.CarePlanId).ShouldBe(
            (MilestoneCompletionSource.Task, (Guid?)taskId, caseId, activated.CarePlanId));
        message.ApplicationProperties[CloudEventProperties.Type].ShouldBe("carebridge.care-management.milestone-completed");
        message.ApplicationProperties[CloudEventProperties.Source].ShouldBe("/carebridge/care-management");
        (message.ApplicationProperties["parent-id"] as string).ShouldNotBeNull().ShouldContain(producer.TraceId.ToHexString());
        (await MilestoneAsync(call.MilestoneId)).ShouldBe(("Completed", "Task", taskId));
    }

    [IntegrationFact]
    public async Task AppointmentCompleted_CompletesTheMilestone_WithTheAppointment()
    {
        var (caseId, activated) = await OpenCaseAsync("PT-700202");
        var cardiology = activated.Milestones.Single(m => m.MilestoneCode == Cardiology);
        var appointmentId = Guid.CreateVersion7();

        await fixture.SendAsync(new AppointmentCompleted(appointmentId, caseId, AppointmentType.Specialist, DateTimeOffset.UtcNow, cardiology.MilestoneId));

        var (_, completed) = await fixture.ReadAsync<MilestoneCompleted>(e => e.MilestoneId == cardiology.MilestoneId);
        (completed.Source, completed.AppointmentId).ShouldBe((MilestoneCompletionSource.Appointment, (Guid?)appointmentId));
        (await MilestoneAsync(cardiology.MilestoneId)).ShouldBe(("Completed", "Appointment", appointmentId));
    }

    [IntegrationFact]
    public async Task TheSameTaskCompleted_DeliveredAgain_CompletesOnce_AndPublishesOnce()
    {
        var (caseId, activated) = await OpenCaseAsync("PT-700203");
        var call = activated.Milestones.Single(m => m.MilestoneCode == Call);
        var taskCompleted = new TaskCompleted(Guid.CreateVersion7(), caseId, Guid.CreateVersion7(), DateTimeOffset.UtcNow, MilestoneId: call.MilestoneId);
        var messageId = Guid.CreateVersion7();

        // The broker redelivers the same message (same id) and coordination republishes it (a new id).
        await fixture.SendAsync(taskCompleted, messageId.ToString());
        await fixture.ReadAsync<MilestoneCompleted>(e => e.MilestoneId == call.MilestoneId);
        var resolvedAt = await ResolvedAtAsync(call.MilestoneId);
        await fixture.SendAsync(taskCompleted, messageId.ToString());
        await fixture.SendAsync(taskCompleted, messageId.ToString());
        var republishedId = Guid.CreateVersion7();
        await fixture.SendAsync(taskCompleted, republishedId.ToString());
        await WaitUntilHandledAsync(republishedId);

        (await fixture.ReadAllAsync<MilestoneCompleted>(e => e.MilestoneId == call.MilestoneId, TimeSpan.FromSeconds(3)))
            .Count.ShouldBe(1, "one completion, one event");
        (await InboxCountAsync(messageId)).ShouldBe(1, "the inbox keeps one row per message id");
        (await ResolvedAtAsync(call.MilestoneId)).ShouldBe(resolvedAt, "the milestone was not saved again");
        (await DeadLettersAsync(messageId)).ShouldBe(0);
        (await DeadLettersAsync(republishedId)).ShouldBe(0);
    }

    [IntegrationFact]
    public async Task TaskCompleted_ForACompletedOrUnknownMilestone_IsDropped_WithoutAnEventOrADeadLetter()
    {
        using var client = fixture.CreateClient(Personas.Cora);
        var (caseId, activated) = await OpenCaseAsync("PT-700204");
        var call = activated.Milestones.Single(m => m.MilestoneCode == Call);
        await CompleteAsCoordinatorAsync(client, caseId, call.MilestoneId);
        await fixture.ReadAsync<MilestoneCompleted>(e => e.MilestoneId == call.MilestoneId);

        var unknownMilestone = Guid.CreateVersion7();
        var forCompleted = await fixture.SendAsync(new TaskCompleted(Guid.CreateVersion7(), caseId, Guid.CreateVersion7(), DateTimeOffset.UtcNow, MilestoneId: call.MilestoneId));
        var forUnknown = await fixture.SendAsync(new TaskCompleted(Guid.CreateVersion7(), caseId, Guid.CreateVersion7(), DateTimeOffset.UtcNow, MilestoneId: unknownMilestone));
        await WaitUntilHandledAsync(Guid.Parse(forCompleted));
        await WaitUntilHandledAsync(Guid.Parse(forUnknown));

        var events = await fixture.ReadAllAsync<MilestoneCompleted>(e => e.CaseId == caseId, TimeSpan.FromSeconds(3));
        events.ShouldHaveSingleItem().Source.ShouldBe(MilestoneCompletionSource.Manual, "only the coordinator's completion");
        (await MilestoneAsync(call.MilestoneId)).ShouldBe(("Completed", "Manual", (Guid?)null));
        (await DeadLettersAsync(Guid.Parse(forCompleted))).ShouldBe(0);
        (await DeadLettersAsync(Guid.Parse(forUnknown))).ShouldBe(0);
    }

    private static ActivityListener ListenToAll()
    {
        var listener = new ActivityListener
        {
            ShouldListenTo = _ => true,
            Sample = (ref ActivityCreationOptions<ActivityContext> _) => ActivitySamplingResult.AllDataAndRecorded,
        };
        ActivitySource.AddActivityListener(listener);
        return listener;
    }

    private async Task<(Guid CaseId, CarePlanActivated Activated)> OpenCaseAsync(string patientRef)
    {
        using var client = fixture.CreateClient(Personas.Cora);
        using var response = await client.PostAsJsonAsync(
            "/api/v1/cases",
            new { patientRef, primaryDiagnosis = "I50.9", dischargeDate = DateOnly.FromDateTime(DateTime.UtcNow).AddDays(-1) },
            CancellationToken);
        response.StatusCode.ShouldBe(HttpStatusCode.Created, await response.Content.ReadAsStringAsync(CancellationToken));
        var caseId = (await response.Content.ReadFromJsonAsync<IdOnly>(CancellationToken)).ShouldNotBeNull().Id;
        var (_, activated) = await fixture.ReadAsync<CarePlanActivated>(e => e.CaseId == caseId);
        return (caseId, activated);
    }

    private static async Task CompleteAsCoordinatorAsync(HttpClient client, Guid caseId, Guid milestoneId)
    {
        using var plan = await client.GetAsync($"/api/v1/cases/{caseId}/care-plan", CancellationToken);
        plan.StatusCode.ShouldBe(HttpStatusCode.OK);
        using var request = new HttpRequestMessage(HttpMethod.Post, $"/api/v1/cases/{caseId}/care-plan/milestones/{milestoneId}:complete");
        request.Headers.IfMatch.Add(plan.Headers.ETag.ShouldNotBeNull());
        using var response = await client.SendAsync(request, CancellationToken);
        response.StatusCode.ShouldBe(HttpStatusCode.OK, await response.Content.ReadAsStringAsync(CancellationToken));
    }

    private async Task<(string Status, string? SourceKind, Guid? ReferenceId)> MilestoneAsync(Guid milestoneId)
    {
        await using var connection = await fixture.Database.OpenConnectionAsync(CancellationToken);
        await using var command = new Npgsql.NpgsqlCommand(
            "select status, completed_by_kind, completed_by_reference_id from milestones where id = @id", connection);
        command.Parameters.AddWithValue("id", milestoneId);
        await using var reader = await command.ExecuteReaderAsync(CancellationToken);
        (await reader.ReadAsync(CancellationToken)).ShouldBeTrue();
        return (reader.GetString(0), reader.IsDBNull(1) ? null : reader.GetString(1), reader.IsDBNull(2) ? null : reader.GetGuid(2));
    }

    private async Task<DateTime> ResolvedAtAsync(Guid milestoneId)
    {
        await using var connection = await fixture.Database.OpenConnectionAsync(CancellationToken);
        await using var command = new Npgsql.NpgsqlCommand("select resolved_at from milestones where id = @id", connection);
        command.Parameters.AddWithValue("id", milestoneId);
        return (DateTime)(await command.ExecuteScalarAsync(CancellationToken)).ShouldNotBeNull();
    }

    private Task<long> InboxCountAsync(Guid messageId) =>
        CareManagementIntegrationFixture.ScalarAsync(fixture.Database, "select count(*) from wolverine.wolverine_incoming_envelopes where id = @id", ("id", messageId));

    private Task<long> DeadLettersAsync(Guid messageId) =>
        CareManagementIntegrationFixture.ScalarAsync(fixture.Database, "select count(*) from wolverine.wolverine_dead_letters where id = @id", ("id", messageId));

    /// <summary>Waits until the inbox has marked the message handled, so a "nothing happened" check is not premature.</summary>
    private Task WaitUntilHandledAsync(Guid messageId) =>
        Eventually.UntilAsync(
            async _ => await CareManagementIntegrationFixture.ScalarAsync(
                fixture.Database,
                "select count(*) from wolverine.wolverine_incoming_envelopes where id = @id and status = 'Handled'",
                ("id", messageId)) == 1,
            TimeSpan.FromSeconds(30),
            $"message {messageId} is handled",
            cancellationToken: CancellationToken);

    private sealed record IdOnly(Guid Id);
}
