using CareBridge.BuildingBlocks.Testing.Auth;
using CareBridge.BuildingBlocks.Testing.Categories;
using CareBridge.BuildingBlocks.Testing.Time;
using CareManagement.Contracts;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;
using Monitoring.Api.Features.RaiseAlerts;
using Monitoring.Api.Features.RaiseMissedMilestoneAlerts;
using Monitoring.Api.Infrastructure.Persistence;
using Monitoring.Api.Tests.Infrastructure;
using Monitoring.Domain.Alerts;
using Monitoring.Domain.Rules;
using Wolverine;
using Published = Monitoring.Contracts;

namespace Monitoring.Api.Tests.Features;

/// <summary>
/// Care-management's <see cref="MilestoneMissed"/> consumed by monitoring (#71) on the real host and a real PostgreSQL:
/// with a fake clock, a missed milestone raises exactly one High <c>missedMilestone</c> alert at the clock's time, however
/// often the event is handled; through Wolverine, the alert's <c>alert-raised</c> is cascaded with the milestone id and no
/// escalation is scheduled; copies handled concurrently all succeed (the lost race is retried) and store one alert. The
/// broker is stubbed here; Monitoring.Integration.Tests delivers the event through the Service Bus emulator. Every
/// identifier is synthetic.
/// </summary>
[Collection(MonitoringApiTestGroup.Name)]
public sealed class MilestoneMissedConsumerTests(MonitoringApiFactory factory)
{
    private const string Call = "follow-up-call-48h";

    private static readonly DateOnly DueOn = new(2026, 12, 1);

    private static readonly DateTimeOffset MissedAt = new(2026, 12, 4, 0, 0, 0, TimeSpan.Zero);

    private static CancellationToken CancellationToken => TestContext.Current.CancellationToken;

    [IntegrationFact]
    public async Task MissedMilestone_WithAFakeClock_RaisesExactlyOneAlert_AtTheClocksTime()
    {
        using var client = factory.CreateClient(Personas.Cora);
        var clock = TestClock.Create(MissedAt.AddMinutes(1));
        var missed = Missed();

        var first = await HandleAsync(missed, clock);
        clock.Advance(TimeSpan.FromMinutes(5));
        var again = await HandleAsync(missed, clock);

        first.OfType<Published.AlertRaised>().ShouldHaveSingleItem();
        again.ShouldBeEmpty("the milestone has its alert already");
        var alert = (await AlertApi.ListAsync(client, $"caseId={missed.CaseId}")).Items.ShouldHaveSingleItem();
        alert.Type.ShouldBe(AlertType.MissedMilestone);
        alert.Severity.ShouldBe(Severity.High);
        alert.Status.ShouldBe(AlertStatus.Open);
        alert.MilestoneId.ShouldBe(missed.MilestoneId);
        alert.RaisedAt.ShouldBe(MissedAt.AddMinutes(1), "the alert is raised at the handler's clock, not at the event's time");
        alert.Title.ShouldBe("Missed care-plan milestone: follow-up-call-48h");
        alert.Description.ShouldBe(
            "Milestone follow-up-call-48h was due on 2026-12-01 and was neither completed nor skipped within its grace period. "
            + "Care management marked it missed on 2026-12-04 at 00:00 UTC.");
        alert.RuleId.ShouldBeNull();
        alert.ObservationId.ShouldBeNull();
        alert.Evidence.ShouldBeNull();
    }

    [IntegrationFact]
    public async Task MissedMilestone_ThroughWolverine_CascadesAlertRaised_AndSchedulesNoEscalation()
    {
        using var client = factory.CreateClient(Personas.Cora);
        var missed = Missed();

        var (_, session) = await factory.TrackAsync(() => InvokeAsync(missed));

        var alert = (await AlertApi.ListAsync(client, $"caseId={missed.CaseId}")).Items.ShouldHaveSingleItem();
        session.SentEvents<Published.AlertRaised>().ShouldHaveSingleItem().ShouldBe(new Published.AlertRaised(
            alert.Id,
            missed.CaseId,
            Published.AlertType.MissedMilestone,
            Published.AlertSeverity.High,
            alert.RaisedAt,
            MilestoneId: missed.MilestoneId));
        (await ObservationApi.ScalarAsync(
            factory.Database,
            "select count(*) from wolverine.wolverine_incoming_envelopes where status = 'Scheduled' and position(convert_to(@id::text, 'UTF8') in body) > 0",
            alert.Id)).ShouldBe(0L, "a High alert is never escalated");
    }

    [IntegrationFact]
    public async Task MissedMilestone_DeliveredAgain_RaisesNothing_AndPublishesNothing()
    {
        using var client = factory.CreateClient(Personas.Cora);
        var missed = Missed();
        await InvokeAsync(missed);
        var alert = (await AlertApi.ListAsync(client, $"caseId={missed.CaseId}")).Items.ShouldHaveSingleItem();

        // A copy with a new message id, as a producer that published twice would send it; the inbox only knows ids.
        var (_, session) = await factory.TrackAsync(() => InvokeAsync(missed with { MissedAt = MissedAt.AddHours(1) }));

        session.SentEvents().ShouldBeEmpty();
        (await AlertApi.GetAsync(client, alert.Id)).ShouldBeEquivalentTo(alert);
    }

    [IntegrationFact]
    public async Task MissedMilestone_HandledConcurrently_EveryCopySucceeds_AndOneAlertIsStored()
    {
        using var client = factory.CreateClient(Personas.Cora);
        var missed = Missed();
        const int Copies = 6;

        // Separate scopes, so separate transactions that race for the milestone's alert; the losers' unique violations
        // are retried by MilestoneMissedHandler.Configure and find the winner's alert.
        await Task.WhenAll(Enumerable.Range(0, Copies).Select(_ => InvokeAsync(missed)));

        (await ObservationApi.ScalarAsync(factory.Database, "select count(*) from alerts where milestone_id = @id", missed.MilestoneId)).ShouldBe(1L);
        (await AlertApi.ListAsync(client, $"caseId={missed.CaseId}")).Items.ShouldHaveSingleItem().MilestoneId.ShouldBe(missed.MilestoneId);
    }

    [IntegrationFact]
    public async Task MissedMilestone_WithAnEmptyCaseId_IsRefusedAsNonTransient_AndRaisesNothing()
    {
        var missed = Missed() with { CaseId = Guid.Empty };

        await Should.ThrowAsync<CareBridge.BuildingBlocks.Messaging.NonTransientMessageException>(() => HandleAsync(missed, TestClock.Create(MissedAt)));

        (await ObservationApi.ScalarAsync(factory.Database, "select count(*) from alerts where milestone_id = @id", missed.MilestoneId)).ShouldBe(0L);
    }

    private static MilestoneMissed Missed() =>
        new(Guid.CreateVersion7(), Guid.CreateVersion7(), Guid.CreateVersion7(), Call, DueOn, MissedAt);

    /// <summary>Runs the handler directly, in a scope of its own, with an explicit clock.</summary>
    private async Task<OutgoingMessages> HandleAsync(MilestoneMissed missed, TimeProvider clock)
    {
        await using var scope = factory.Services.CreateAsyncScope();
        return await MilestoneMissedHandler.HandleAsync(
            missed,
            scope.ServiceProvider.GetRequiredService<MonitoringDbContext>(),
            scope.ServiceProvider.GetRequiredService<MissedMilestoneAlerting>(),
            clock,
            NullLogger<MilestoneMissedHandler>.Instance,
            CancellationToken);
    }

    /// <summary>Hands the event to Wolverine, as the subscription's listener does: the handler chain, its transaction and error policy.</summary>
    private async Task<bool> InvokeAsync(MilestoneMissed missed)
    {
        await using var scope = factory.Services.CreateAsyncScope();
        await scope.ServiceProvider.GetRequiredService<IMessageBus>().InvokeAsync(missed, CancellationToken);
        return true;
    }
}
