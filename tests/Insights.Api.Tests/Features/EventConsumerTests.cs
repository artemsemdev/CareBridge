using System.Text.Json;
using CareBridge.BuildingBlocks.Api.Pagination;
using CareBridge.BuildingBlocks.Contracts;
using CareBridge.BuildingBlocks.Messaging;
using CareBridge.BuildingBlocks.Testing.Auth;
using CareBridge.BuildingBlocks.Testing.Categories;
using Insights.Api.Features.ProjectEvents;
using Insights.Api.Infrastructure.Persistence;
using Insights.Api.Infrastructure.Projections;
using Insights.Api.Tests.Infrastructure;
using Insights.Domain.Projections;
using Microsoft.Extensions.DependencyInjection;
using Wolverine;
using Cm = CareManagement.Contracts;
using Co = Coordination.Contracts;
using Mo = Monitoring.Contracts;

namespace Insights.Api.Tests.Features;

/// <summary>
/// The consumer, through the real host and database: every consumed event is archived once by its id and projected in
/// the same transaction; copies, concurrent deliveries and events out of order converge; refused events change nothing.
/// </summary>
[Collection(InsightsApiTestGroup.Name)]
public sealed class EventConsumerTests(InsightsApiFactory factory)
{
    private static CancellationToken CancellationToken => TestContext.Current.CancellationToken;

    [IntegrationFact]
    public async Task EveryConsumedEvent_IsArchivedInItsWireFormat_AndOnTheCaseTimeline()
    {
        var (caseId, events) = InsightsApi.CaseHistory(DateTimeOffset.UtcNow);
        events.Select(@event => @event.GetType()).Distinct().Count().ShouldBe(ConsumedEvents.Types.Count, "the history has every consumed event type");

        await InsightsApi.InvokeAllAsync(factory, events);

        (await InsightsApi.ScalarAsync(factory.Database, "select count(*) from event_archive where case_id = @id", caseId)).ShouldBe(events.Count);
        (await InsightsApi.ScalarAsync(factory.Database, "select count(distinct event_type) from event_archive where case_id = @id", caseId)).ShouldBe(20);
        (await InsightsApi.ScalarAsync(
            factory.Database,
            "select count(*) from event_archive where case_id = @id and payload ->> 'caseId' = case_id::text and event_version = 1",
            caseId)).ShouldBe(events.Count, "the payload is the contract's camelCase wire format");

        using var cora = factory.CreateClient(Personas.Cora);
        var timeline = await InsightsApi.GetAsync<PagedResponse<TimelineEntry>>(cora, $"/api/v1/insights/cases/{caseId}/timeline?pageSize=100");
        timeline.Items.Count.ShouldBe(events.Count);
        timeline.Items.Select(entry => entry.EventType).Distinct().Count().ShouldBe(20);
        timeline.Items.ShouldBe(timeline.Items.OrderByDescending(entry => entry.OccurredAt).ThenByDescending(entry => entry.EventId).ToList(), "newest first");
        timeline.Items.ShouldNotContain(entry => entry.Summary.Contains("synthetic-recipient", StringComparison.Ordinal), "no recipient reaches the timeline");
    }

    [IntegrationFact]
    public async Task SameEventId_DeliveredAgain_IsArchivedOnce_AndCountedOnce()
    {
        var raised = new Mo.AlertRaised(Guid.CreateVersion7(), Guid.CreateVersion7(), Mo.AlertType.Threshold, Mo.AlertSeverity.High, DateTimeOffset.UtcNow);
        var envelope = new Envelope { Id = Guid.CreateVersion7() };

        await HandleAsync(raised, envelope);
        await HandleAsync(raised, envelope);
        await HandleAsync(raised, envelope);

        (await InsightsApi.ScalarAsync(factory.Database, "select count(*) from event_archive where event_id = @id", envelope.Id)).ShouldBe(1);
        (await InsightsApi.ScalarAsync(factory.Database, "select count(*) from case_timeline where case_id = @id", raised.CaseId)).ShouldBe(1);
        (await InsightsApi.ScalarAsync(factory.Database, "select count(*) from alert_state where case_id = @id", raised.CaseId)).ShouldBe(1);
        var stats = await InsightsApi.OracleAsync(factory);
        ((long)stats.AlertDays[(AlertDayStats.DayOf(raised.RaisedAt), Domain.Events.AlertSeverity.High)].Raised)
            .ShouldBe(await RaisedOnAsync(raised.RaisedAt, "High"), "the stored count matches the archive");
    }

    [IntegrationFact]
    public async Task SameEventId_HandledConcurrently_IsArchivedAndProjectedOnce()
    {
        var created = new Co.TaskCreated(Guid.CreateVersion7(), Guid.CreateVersion7(), "manual", Co.TaskPriority.Low, DateTimeOffset.UtcNow.AddDays(1), DateTimeOffset.UtcNow);
        var eventId = Guid.CreateVersion7();

        // Separate scopes, so separate transactions racing for the archive's primary key: the losers wait for the winner
        // and insert nothing.
        await Task.WhenAll(Enumerable.Range(0, 6).Select(_ => HandleAsync(created, new Envelope { Id = eventId })));

        (await InsightsApi.ScalarAsync(factory.Database, "select count(*) from event_archive where event_id = @id", eventId)).ShouldBe(1);
        (await InsightsApi.ScalarAsync(factory.Database, "select count(*) from case_timeline where case_id = @id", created.CaseId)).ShouldBe(1);
    }

    [IntegrationFact]
    public async Task DifferentEvents_OfOneTask_HandledConcurrently_AllLand_InTheLatestState()
    {
        var now = DateTimeOffset.UtcNow;
        var taskId = Guid.CreateVersion7();
        var caseId = Guid.CreateVersion7();
        var assignee = Guid.CreateVersion7();
        object[] events =
        [
            new Co.TaskCreated(taskId, caseId, "manual", Co.TaskPriority.Low, now.AddDays(1), now.AddMinutes(-10)),
            new Co.TaskAssigned(taskId, caseId, assignee, Co.TaskPriority.High, now.AddHours(4), now.AddMinutes(-9)),
            new Co.TaskStatusChanged(taskId, caseId, Co.CareTaskStatus.InProgress, Co.CareTaskStatus.Open, now.AddMinutes(-8)),
            new Co.TaskStatusChanged(taskId, caseId, Co.CareTaskStatus.Completed, Co.CareTaskStatus.InProgress, now.AddMinutes(-2)),
            new Co.TaskCompleted(taskId, caseId, assignee, now.AddMinutes(-2)),
        ];

        // Wolverine's pipeline: the row's xmin token or primary key makes all but one writer fail, and the handler's
        // policy retries them on the committed row.
        await Task.WhenAll(events.Select(@event => InsightsApi.InvokeAsync(factory, @event)));

        var oracle = await InsightsApi.OracleAsync(factory);
        var expected = oracle.Tasks[taskId];
        expected.Status.ShouldBe(Domain.Events.CareTaskStatus.Completed);
        expected.AssigneeUserId.ShouldBe(assignee);
        expected.TaskTypeCode.ShouldBe("manual");
        (await InsightsApi.ScalarAsync(factory.Database, "select count(*) from task_state where task_id = @id and status = 'Completed' and assignee_user_id is not null and task_type_code = 'manual' and priority = 'High'", taskId))
            .ShouldBe(1);
        (await InsightsApi.ScalarAsync(factory.Database, "select count(*) from case_timeline where case_id = @id", caseId)).ShouldBe(5);
    }

    [IntegrationFact]
    public async Task EventsOutOfOrder_GiveTheSameRows_AsInOrder()
    {
        var now = DateTimeOffset.UtcNow;
        var (inOrderCase, inOrder) = InsightsApi.CaseHistory(now);
        var (reversedCase, reversed) = InsightsApi.CaseHistory(now);

        await InsightsApi.InvokeAllAsync(factory, inOrder);
        await InsightsApi.InvokeAllAsync(factory, reversed.Reverse());

        // Same shape, different ids: compare the rows of each case without their ids.
        (await CaseRowsAsync(reversedCase)).ShouldBe(await CaseRowsAsync(inOrderCase));
    }

    [IntegrationFact]
    public async Task EventWithAnEmptyCaseId_IsRefusedAsNonTransient_AndArchivesNothing()
    {
        var raised = new Mo.AlertRaised(Guid.CreateVersion7(), Guid.Empty, Mo.AlertType.Threshold, Mo.AlertSeverity.Critical, DateTimeOffset.UtcNow);
        var envelope = new Envelope { Id = Guid.CreateVersion7() };

        await Should.ThrowAsync<NonTransientMessageException>(() => HandleAsync(raised, envelope));

        (await InsightsApi.ScalarAsync(factory.Database, "select count(*) from event_archive where event_id = @id", envelope.Id)).ShouldBe(0);
    }

    [Fact]
    public void ContractMapper_RefusesWhatBreaksTheContract()
    {
        var now = DateTimeOffset.UtcNow;

        Should.Throw<NonTransientMessageException>(() => ContractMapper.ToDomain(new Mo.AlertRaised(Guid.CreateVersion7(), Guid.CreateVersion7(), Mo.AlertType.Threshold, (Mo.AlertSeverity)42, now)));
        Should.Throw<NonTransientMessageException>(() => ContractMapper.ToDomain(new Co.TaskCreated(Guid.CreateVersion7(), Guid.CreateVersion7(), new string('x', 65), Co.TaskPriority.Low, now, now)));
        Should.Throw<NonTransientMessageException>(() => ContractMapper.ToDomain(new Co.TaskCreated(Guid.CreateVersion7(), Guid.CreateVersion7(), " ", Co.TaskPriority.Low, now, now)));
        Should.Throw<NonTransientMessageException>(() => ContractMapper.ToDomain(new Cm.CaseOpened(Guid.Empty, DateOnly.MinValue, now)));
        Should.Throw<NonTransientMessageException>(() => ContractMapper.ToDomain(new object()));
        Should.Throw<NonTransientMessageException>(() => ConsumedEvents.Deserialize("carebridge.unknown.thing", 1, "{}"));
    }

    [Fact]
    public void ContractMapper_MapsEveryContractEnumMember_ByName()
    {
        var now = DateTimeOffset.UtcNow;
        foreach (var status in Enum.GetValues<Cm.CaseStatus>())
        {
            var mapped = ContractMapper.ToDomain(new Cm.CaseStatusChanged(Guid.CreateVersion7(), status, status, now)).Value;
            mapped.ShouldBeOfType<Domain.Events.CaseStatusChanged>().Status.ToString().ShouldBe(status.ToString());
        }

        foreach (var status in Enum.GetValues<Co.CareTaskStatus>())
        {
            ContractMapper.ToDomain(new Co.TaskStatusChanged(Guid.CreateVersion7(), Guid.CreateVersion7(), status, status, now)).Value
                .ShouldBeOfType<Domain.Events.TaskStatusChanged>().Status.ToString().ShouldBe(status.ToString());
        }

        foreach (var status in Enum.GetValues<Co.AppointmentStatus>())
        {
            ContractMapper.ToDomain(new Co.AppointmentStatusChanged(Guid.CreateVersion7(), Guid.CreateVersion7(), status, status, now)).Value
                .ShouldBeOfType<Domain.Events.AppointmentStatusChanged>().Status.ToString().ShouldBe(status.ToString());
        }
    }

    [Fact]
    public void ContractMapper_KeepsInstantsInUtcAtMicrosecondPrecision()
    {
        var instant = new DateTimeOffset(2026, 12, 1, 10, 0, 0, TimeSpan.FromHours(2)).AddTicks(1234567);

        ContractMapper.At(instant).ShouldBe(new DateTimeOffset(2026, 12, 1, 8, 0, 0, TimeSpan.Zero).AddTicks(1234560));
        ContractMapper.At(instant).Offset.ShouldBe(TimeSpan.Zero);
    }

    [Fact]
    public void ConsumedEvents_RoundTripThroughTheArchiveFormat()
    {
        var (_, events) = InsightsApi.CaseHistory(DateTimeOffset.UtcNow);
        foreach (var @event in events)
        {
            var descriptor = IntegrationEventDescriptor.For(@event.GetType());

            var back = ConsumedEvents.Deserialize(descriptor.Type, descriptor.Version, ConsumedEvents.Serialize(@event));

            // Compared as JSON: a record's list member (a care plan's milestones) compares by reference.
            Describe(ContractMapper.ToDomain(back)).ShouldBe(Describe(ContractMapper.ToDomain(@event)), descriptor.Type);
        }
    }

    private static string Describe(Domain.Events.CareEvent careEvent) =>
        $"{careEvent.Value!.GetType().Name} {JsonSerializer.Serialize(careEvent.Value, careEvent.Value.GetType())}";

    private async Task HandleAsync(object message, Envelope envelope)
    {
        await using var scope = factory.Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<InsightsDbContext>();
        var projector = scope.ServiceProvider.GetRequiredService<EventProjector>();
        await projector.ProjectAsync(db, envelope.Id, message, CancellationToken);
    }

    private Task<long> RaisedOnAsync(DateTimeOffset raisedAt, string severity) =>
        InsightsApi.ScalarAsync(
            factory.Database,
            $"select coalesce(sum(raised), 0) from alert_stats_daily where day = '{AlertDayStats.DayOf(raisedAt):yyyy-MM-dd}' and severity = '{severity}'");

    private async Task<string[]> CaseRowsAsync(Guid caseId)
    {
        await using var connection = await factory.Database.OpenConnectionAsync(CancellationToken);
        await using var command = new Npgsql.NpgsqlCommand(
            """
            select 'case ' || status || ' ' || discharged_on || ' ' || coalesce(readmitted_at::text, '-') from case_state where case_id = @id
            union all select 'alert ' || severity || ' ' || (resolved_at is null)::text || ' ' || (escalated_at is null)::text from alert_state where case_id = @id
            union all select 'task ' || coalesce(status, '-') || ' ' || coalesce(priority, '-') || ' ' || coalesce(task_type_code, '-') || ' ' || (assignee_user_id is null)::text from task_state where case_id = @id
            union all select 'milestone ' || milestone_code || ' ' || status from milestone_state where case_id = @id
            union all select 'appointment ' || coalesce(status, '-') || ' ' || coalesce(appointment_type, '-') || ' ' || (missed_at is null)::text from appointment_state where case_id = @id
            union all select 'timeline ' || category || ' ' || summary from case_timeline where case_id = @id
            """,
            connection);
        command.Parameters.AddWithValue("id", caseId);
        var rows = new List<string>();
        await using var reader = await command.ExecuteReaderAsync(CancellationToken);
        while (await reader.ReadAsync(CancellationToken))
        {
            rows.Add(reader.GetString(0));
        }

        return [.. rows.Order(StringComparer.Ordinal)];
    }
}
