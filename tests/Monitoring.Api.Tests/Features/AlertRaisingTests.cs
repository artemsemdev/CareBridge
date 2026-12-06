using CareBridge.BuildingBlocks.Testing.Auth;
using CareBridge.BuildingBlocks.Testing.Categories;
using CareBridge.BuildingBlocks.Testing.Waiting;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Monitoring.Api.Features.EscalateAlerts;
using Monitoring.Api.Features.EvaluateRules;
using Monitoring.Api.Features.RaiseAlerts;
using Monitoring.Api.Infrastructure.Persistence;
using Monitoring.Api.Tests.Infrastructure;
using Monitoring.Domain.Alerts;
using Monitoring.Domain.Rules;
using Wolverine;
using Published = Monitoring.Contracts;

namespace Monitoring.Api.Tests.Features;

/// <summary>
/// How hits become alerts on the real host and a real PostgreSQL: the alert and its <c>alert-raised</c> commit with the
/// evaluation; repeats within the window, retries and concurrent evaluations never raise a second alert of a rule for a
/// case; a Critical alert's escalation is scheduled with it and runs, at explicit instants here, exactly once; and a
/// missed milestone raises at most one alert. Every reading is synthetic.
/// </summary>
[Collection(MonitoringApiTestGroup.Name)]
public sealed class AlertRaisingTests(MonitoringApiFactory factory)
{
    private static readonly TimeSpan Sla = TimeSpan.FromMinutes(15);

    private static CancellationToken CancellationToken => TestContext.Current.CancellationToken;

    [IntegrationFact]
    public async Task AbnormalReading_RaisesAnAlertWithinABoundedWait_AndPublishesAlertRaised()
    {
        using var client = factory.CreateClient(Personas.Cora);
        var caseId = Guid.CreateVersion7();

        var (observation, session) = await factory.TrackAsync(() => ObservationApi.RecordAsync(client, AlertApi.CriticalOxygen(caseId)));

        var alert = (await AlertApi.WaitForAlertsAsync(client, caseId, found => found.Count == 1, "86 % raises an alert within 30 s")).Single();
        alert.Severity.ShouldBe(Severity.Critical);
        alert.ObservationId.ShouldBe(observation.Id);
        session.SentEvents<Published.AlertRaised>().ShouldHaveSingleItem().ShouldBe(new Published.AlertRaised(
            alert.Id,
            caseId,
            Published.AlertType.Threshold,
            Published.AlertSeverity.Critical,
            alert.RaisedAt,
            "threshold.oxygen-saturation",
            1,
            observation.Id,
            EffectiveAt: observation.EffectiveAt));
    }

    [IntegrationFact]
    public async Task BackDatedReading_RaisesItsAlertNow_WithTheReadingsTime_AndTheSlaFromTheRaise()
    {
        using var client = factory.CreateClient(Personas.Cora);
        var caseId = Guid.CreateVersion7();
        var takenAt = DateTimeOffset.UtcNow.AddDays(-12);
        var before = DateTimeOffset.UtcNow;

        var (observation, session) = await factory.TrackAsync(() => ObservationApi.RecordAsync(
            client, ObservationApi.Reading(caseId, 86m, takenAt, code: "59408-5", unit: "%")));

        var alert = (await AlertApi.WaitForAlertsAsync(client, caseId, found => found.Count == 1, "a back-dated 86 % raises an alert")).Single();
        alert.RaisedAt.ShouldBeGreaterThanOrEqualTo(before.AddSeconds(-1), "the alert is raised when the reading is evaluated");
        alert.Evidence.ShouldNotBeNull().Readings.Single().EffectiveAt.ShouldBe(observation.EffectiveAt);
        var raised = session.SentEvents<Published.AlertRaised>().ShouldHaveSingleItem();
        raised.RaisedAt.ShouldBe(alert.RaisedAt);
        raised.EffectiveAt.ShouldBe(observation.EffectiveAt);
        raised.EffectiveAt!.Value.ShouldBe(takenAt, TimeSpan.FromMilliseconds(1));

        var dueAt = await Eventually.ReturnsAsync(
            _ => ScheduledEscalationAsync(alert.Id),
            found => found is not null,
            TimeSpan.FromSeconds(30),
            "the escalation is scheduled from the raise, not the reading",
            cancellationToken: CancellationToken);
        dueAt!.Value.ShouldBe(alert.RaisedAt + Sla, TimeSpan.FromMilliseconds(1));
        alert.EscalatedAt.ShouldBeNull();
    }

    [IntegrationFact]
    public async Task CriticalAlert_SchedulesItsEscalationAtTheSla()
    {
        using var client = factory.CreateClient(Personas.Cora);

        var alert = await AlertApi.RaiseAsync(client, AlertApi.CriticalOxygen);

        var dueAt = await Eventually.ReturnsAsync(
            _ => ScheduledEscalationAsync(alert.Id),
            found => found is not null,
            TimeSpan.FromSeconds(30),
            "the escalation is scheduled with the alert",
            cancellationToken: CancellationToken);
        dueAt!.Value.ShouldBe(alert.RaisedAt + Sla, TimeSpan.FromMilliseconds(1));
    }

    [IntegrationFact]
    public async Task HighAlert_SchedulesNoEscalation()
    {
        using var client = factory.CreateClient(Personas.Cora);

        var alert = await AlertApi.RaiseAsync(client, AlertApi.FastHeartRate);

        (await ScheduledEscalationAsync(alert.Id)).ShouldBeNull();
    }

    [IntegrationFact]
    public async Task Escalation_RunsAtTheSla_OnlyForAnOpenAlert_AndOnlyOnce()
    {
        using var client = factory.CreateClient(Personas.Cora);
        var alert = await AlertApi.RaiseAsync(client, AlertApi.CriticalOxygen);

        (await EscalateAsync(alert.Id, alert.RaisedAt + Sla - TimeSpan.FromSeconds(1))).ShouldBe(EscalationOutcome.NotDue(alert.RaisedAt + Sla));
        (await AlertApi.GetAsync(client, alert.Id)).EscalatedAt.ShouldBeNull();

        var (outcome, session) = await factory.TrackAsync(() => EscalateAsync(alert.Id, alert.RaisedAt + Sla));

        outcome.ShouldBe(EscalationOutcome.Escalated);
        var escalated = await AlertApi.GetAsync(client, alert.Id);
        escalated.EscalatedAt.ShouldBe(alert.RaisedAt + Sla);
        escalated.Status.ShouldBe(AlertStatus.Open);
        session.SentEvents<Published.AlertEscalated>().ShouldHaveSingleItem().ShouldBe(new Published.AlertEscalated(
            alert.Id, alert.CaseId, Published.AlertType.Threshold, Published.AlertSeverity.Critical, alert.RaisedAt, alert.RaisedAt + Sla, "threshold.oxygen-saturation"));
        (await AlertApi.ListAsync(client, $"caseId={alert.CaseId}&escalated=true")).Items.ShouldHaveSingleItem().Id.ShouldBe(alert.Id);

        var (again, replay) = await factory.TrackAsync(() => EscalateAsync(alert.Id, alert.RaisedAt + Sla + TimeSpan.FromMinutes(5)));

        again.ShouldBe(EscalationOutcome.Unchanged);
        replay.SentEvents().ShouldBeEmpty();
        (await AlertApi.GetAsync(client, alert.Id)).EscalatedAt.ShouldBe(alert.RaisedAt + Sla);
    }

    [IntegrationFact]
    public async Task Escalation_OfAnAlertAcknowledgedInTime_ChangesNothing()
    {
        using var client = factory.CreateClient(Personas.Cora);
        var acknowledged = await AlertApi.AcknowledgedAsync(client, await AlertApi.RaiseAsync(client, AlertApi.CriticalOxygen));

        (await EscalateAsync(acknowledged.Id, acknowledged.RaisedAt + Sla)).ShouldBe(EscalationOutcome.Unchanged);

        (await AlertApi.GetAsync(client, acknowledged.Id)).ShouldBeEquivalentTo(acknowledged);
    }

    [IntegrationFact]
    public async Task Escalation_OfAnUnknownAlert_IsDropped() =>
        (await EscalateAsync(Guid.CreateVersion7(), DateTimeOffset.UtcNow)).ShouldBe(EscalationOutcome.Unchanged);

    [IntegrationFact]
    public async Task RepeatWithinTheWindow_CountsOnTheAlert_InsteadOfRaisingAnother()
    {
        using var client = factory.CreateClient(Personas.Cora);
        var caseId = Guid.CreateVersion7();
        var first = await ObservationApi.RecordAsync(client, AlertApi.HighOxygen(caseId));
        await factory.RuleHits.WaitForAsync(caseId, hits => hits.Count == 1, "the first reading is evaluated");

        var second = await ObservationApi.RecordAsync(client, AlertApi.HighOxygen(caseId));
        await factory.RuleHits.WaitForAsync(caseId, hits => hits.Count == 2, "the second reading is evaluated");

        var alert = (await AlertApi.WaitForAlertsAsync(client, caseId, found => found.Count == 1, "one alert")).Single();
        alert.RepeatCount.ShouldBe(1);
        alert.ObservationIds.ShouldBe([first.Id, second.Id]);
        alert.ObservationId.ShouldBe(first.Id);
        alert.LastOccurredAt.ShouldBeGreaterThan(alert.RaisedAt);
    }

    [IntegrationFact]
    public async Task MoreSevereHit_RaisesANewAlert_WhichThenAbsorbsTheRepeats()
    {
        using var client = factory.CreateClient(Personas.Cora);
        var caseId = Guid.CreateVersion7();
        await AlertApi.RecordAndWaitAsync(client, caseId, AlertApi.HighOxygen(caseId), 1);
        await AlertApi.RecordAndWaitAsync(client, caseId, AlertApi.CriticalOxygen(caseId), 2);

        await ObservationApi.RecordAsync(client, AlertApi.HighOxygen(caseId));
        await factory.RuleHits.WaitForAsync(caseId, hits => hits.Count == 3, "the third reading is evaluated");

        var alerts = await AlertApi.WaitForAlertsAsync(client, caseId, found => found.Count == 2, "two alerts");
        alerts.Select(alert => (alert.Severity, alert.RepeatCount)).ShouldBe([(Severity.Critical, 1), (Severity.High, 0)]);
    }

    [IntegrationFact]
    public async Task HitAfterTheAlertWasResolved_RaisesANewAlert()
    {
        using var client = factory.CreateClient(Personas.Cora);
        var caseId = Guid.CreateVersion7();
        var first = (await AlertApi.RecordAndWaitAsync(client, caseId, AlertApi.FastHeartRate(caseId), 1)).Single();
        await AlertApi.ResolvedAsync(client, first);

        var alerts = await AlertApi.RecordAndWaitAsync(client, caseId, AlertApi.FastHeartRate(caseId), 2);

        alerts.Select(alert => alert.Status).ShouldBe([AlertStatus.Resolved, AlertStatus.Open]);
        alerts.ShouldAllBe(alert => alert.RepeatCount == 0);
    }

    [IntegrationFact]
    public async Task ConcurrentHitsOfOneRule_RaiseExactlyOneAlert()
    {
        using var client = factory.CreateClient(Personas.Cora);
        var caseId = Guid.CreateVersion7();
        const int Readings = 6;

        // Separate requests, so separate evaluations that run in parallel on the local queue and race for the alert.
        var recorded = await Task.WhenAll(Enumerable.Range(0, Readings)
            .Select(_ => ObservationApi.RecordAsync(client, AlertApi.HighOxygen(caseId))));
        await factory.RuleHits.WaitForAsync(caseId, hits => hits.Count == Readings, "every evaluation commits, retried after a lost race");

        var alert = (await AlertApi.WaitForAlertsAsync(client, caseId, found => found.Count >= 1, "the alert")).ShouldHaveSingleItem();
        alert.RepeatCount.ShouldBe(Readings - 1);
        alert.ObservationIds.ShouldBe(recorded.Select(observation => observation.Id), ignoreOrder: true);
    }

    [IntegrationFact]
    public async Task RedeliveredEvaluation_RaisesNothingNew_AndPublishesNothing()
    {
        using var client = factory.CreateClient(Personas.Cora);
        var caseId = Guid.CreateVersion7();
        var observation = await ObservationApi.RecordAsync(client, AlertApi.CriticalOxygen(caseId));
        var alert = (await AlertApi.WaitForAlertsAsync(client, caseId, found => found.Count == 1, "the alert")).Single();
        await factory.RuleHits.WaitForAsync(caseId, hits => hits.Count == 1, "the evaluation finished");

        var (_, session) = await factory.TrackAsync(async () =>
        {
            await using var scope = factory.Services.CreateAsyncScope();
            await scope.ServiceProvider.GetRequiredService<IMessageBus>().InvokeAsync(new EvaluateObservationRules([observation.Id]), CancellationToken);
            return true;
        });

        await factory.RuleHits.WaitForAsync(caseId, hits => hits.Count == 2, "the redelivered evaluation reached the port");
        (await AlertApi.GetAsync(client, alert.Id)).ShouldBeEquivalentTo(alert);
        (await AlertApi.ListAsync(client, $"caseId={caseId}")).Items.Count.ShouldBe(1);
        session.SentEvents().ShouldBeEmpty();
    }

    [IntegrationFact]
    public async Task MissedMilestone_RaisesOneAlert_HoweverOftenItIsDelivered()
    {
        using var client = factory.CreateClient(Personas.Cora);
        var missed = new MissedMilestone(Guid.CreateVersion7(), Guid.CreateVersion7(), Severity.High, "Missed: follow-up call within 48 hours", "Due 2 days after discharge.");

        var first = await RaiseForMilestoneAsync(missed);
        var again = await RaiseForMilestoneAsync(missed);

        first.Raised.ShouldBeTrue();
        first.Error.ShouldBeNull();
        first.Outgoing.OfType<Published.AlertRaised>().ShouldHaveSingleItem().MilestoneId.ShouldBe(missed.MilestoneId);
        again.ShouldBe(new MissedMilestoneOutcome(first.AlertId, Raised: false, Error: null, again.Outgoing));
        again.Outgoing.ShouldBeEmpty();
        var alert = (await AlertApi.ListAsync(client, $"caseId={missed.CaseId}")).Items.ShouldHaveSingleItem();
        alert.Type.ShouldBe(AlertType.MissedMilestone);
        alert.MilestoneId.ShouldBe(missed.MilestoneId);
        alert.RuleId.ShouldBeNull();
        alert.Evidence.ShouldBeNull();
    }

    [IntegrationFact]
    public async Task MissedMilestone_ConcurrentDeliveries_StoreOneAlert()
    {
        var missed = new MissedMilestone(Guid.CreateVersion7(), Guid.CreateVersion7(), Severity.Critical, "Missed: medication review", string.Empty);

        var outcomes = await Task.WhenAll(Enumerable.Range(0, 4).Select(async _ =>
        {
            try
            {
                return (await RaiseForMilestoneAsync(missed)).Raised;
            }
            catch (DbUpdateException)
            {
                // The unique index refused the loser; its handler's retry would find the winner's alert.
                return false;
            }
        }));

        outcomes.Count(raised => raised).ShouldBe(1);
        (await ObservationApi.ScalarAsync(factory.Database, "select count(*) from alerts where milestone_id = @id", missed.MilestoneId)).ShouldBe(1L);
    }

    [IntegrationFact]
    public async Task MissedMilestone_Invalid_IsRefusedByTheDomain()
    {
        var outcome = await RaiseForMilestoneAsync(new MissedMilestone(Guid.CreateVersion7(), Guid.CreateVersion7(), Severity.High, " ", string.Empty));

        outcome.Raised.ShouldBeFalse();
        outcome.AlertId.ShouldBeNull();
        outcome.Error.ShouldNotBeNull();
    }

    private async Task<EscalationOutcome> EscalateAsync(Guid alertId, DateTimeOffset now)
    {
        await using var scope = factory.Services.CreateAsyncScope();
        return await scope.ServiceProvider.GetRequiredService<AlertEscalator>().EscalateAsync(alertId, now, CancellationToken);
    }

    private async Task<MissedMilestoneOutcome> RaiseForMilestoneAsync(MissedMilestone missed)
    {
        await using var scope = factory.Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<MonitoringDbContext>();
        return await scope.ServiceProvider.GetRequiredService<MissedMilestoneAlerting>().RaiseAsync(db, missed, DateTimeOffset.UtcNow, CancellationToken);
    }

    private async Task<DateTimeOffset?> ScheduledEscalationAsync(Guid alertId) =>
        await ObservationApi.ScalarAsync(
            factory.Database,
            "select execution_time from wolverine.wolverine_incoming_envelopes "
            + "where status = 'Scheduled' and position(convert_to(@id::text, 'UTF8') in body) > 0",
            alertId) switch
        {
            DateTime at => new DateTimeOffset(DateTime.SpecifyKind(at, DateTimeKind.Utc)),
            DateTimeOffset at => at,
            _ => null,
        };
}
