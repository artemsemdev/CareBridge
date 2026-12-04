using CareBridge.BuildingBlocks.Messaging;
using CareBridge.BuildingBlocks.Security;
using CareBridge.BuildingBlocks.Testing.Auth;
using CareBridge.BuildingBlocks.Testing.Categories;
using CareBridge.BuildingBlocks.Testing.Time;
using Coordination.Api.Features.CreateAlertTasks;
using Coordination.Api.Features.TaskSettings;
using Coordination.Api.Infrastructure.Persistence;
using Coordination.Api.Infrastructure.Telemetry;
using Coordination.Api.Tests.Infrastructure;
using Coordination.Domain.CareTasks;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using Wolverine;
using Alerts = Monitoring.Contracts;
using Published = Coordination.Contracts;

namespace Coordination.Api.Tests.Features;

/// <summary>
/// Monitoring's <see cref="Alerts.AlertRaised"/> consumed by coordination (#77) on the real host and a real PostgreSQL:
/// an alert creates exactly one task, due its SLA after the alert was raised, however often and however concurrently the
/// event is handled; through Wolverine the task's <c>task-created</c> is cascaded; a missed-milestone alert's task carries
/// the milestone, and completing it publishes <c>task-completed</c> with it; an alert below the minimum severity creates
/// nothing; an event that breaks the contract is refused as non-transient. The broker is stubbed here;
/// Coordination.Integration.Tests delivers the event through the Service Bus emulator. Every identifier is synthetic.
/// </summary>
[Collection(CoordinationApiTestGroup.Name)]
public sealed class AlertRaisedConsumerTests(CoordinationApiFactory factory)
{
    private static readonly DateTimeOffset RaisedAt = new(2026, 12, 1, 8, 0, 0, TimeSpan.Zero);

    private static CancellationToken CancellationToken => TestContext.Current.CancellationToken;

    [IntegrationFact]
    public async Task AlertRaised_CreatesOneTask_DueItsSlaAfterTheAlert_AtTheClocksTime()
    {
        using var client = factory.CreateClient(Personas.Cora);
        var alert = Raised(Alerts.AlertSeverity.Critical);
        var clock = TestClock.Create(RaisedAt.AddSeconds(2));

        var first = await HandleAsync(alert, clock);
        var again = await HandleAsync(alert with { RaisedAt = RaisedAt.AddMinutes(1) }, clock);

        first.OfType<Published.TaskCreated>().ShouldHaveSingleItem();
        again.ShouldBeEmpty("the alert has its task already");
        var task = (await TaskApi.ListAsync(client, $"caseId={alert.CaseId}")).Items.ShouldHaveSingleItem();
        task.ShouldSatisfyAllConditions(
            () => task.AlertId.ShouldBe(alert.AlertId),
            () => task.Type.ShouldBe(TaskType.AlertFollowUp),
            () => task.Priority.ShouldBe(TaskPriority.Urgent),
            () => task.Status.ShouldBe(CareTaskStatus.Open),
            () => task.Title.ShouldBe("Review Critical threshold alert: threshold.oxygen-saturation"),
            () => task.DueAt.ShouldBe(RaisedAt.AddHours(1), "the Urgent SLA from the alert's raise time"),
            () => task.OpenedAt.ShouldBe(RaisedAt.AddSeconds(2), "the task is created at the handler's clock"));
    }

    [IntegrationFact]
    public async Task AlertRaised_ThroughWolverine_CascadesTaskCreated()
    {
        using var client = factory.CreateClient(Personas.Cora);
        var alert = Raised(Alerts.AlertSeverity.Medium);

        var (_, session) = await factory.TrackAsync(() => InvokeAsync(alert));

        var task = (await TaskApi.ListAsync(client, $"caseId={alert.CaseId}")).Items.ShouldHaveSingleItem();
        session.SentEvents<Published.TaskCreated>().ShouldHaveSingleItem().ShouldBe(new Published.TaskCreated(
            task.Id, alert.CaseId, "alert-follow-up", Published.TaskPriority.Medium, task.DueAt, task.OpenedAt, alert.AlertId));
    }

    [IntegrationFact]
    public async Task AlertRaised_DeliveredAgain_CreatesNothing_AndPublishesNothing()
    {
        using var client = factory.CreateClient(Personas.Cora);
        var alert = Raised(Alerts.AlertSeverity.High);
        await InvokeAsync(alert);
        var task = (await TaskApi.ListAsync(client, $"caseId={alert.CaseId}")).Items.ShouldHaveSingleItem();

        // A copy with a new message id, as a producer that published twice would send it; the inbox only knows ids.
        var (_, session) = await factory.TrackAsync(() => InvokeAsync(alert));

        session.SentEvents().ShouldBeEmpty();
        (await TaskApi.GetAsync(client, task.Id)).ShouldBeEquivalentTo(task);
    }

    [IntegrationFact]
    public async Task AlertRaised_HandledConcurrently_EveryCopySucceeds_AndOneTaskIsStored()
    {
        var alert = Raised(Alerts.AlertSeverity.Critical);
        const int Copies = 6;

        // Separate scopes, so separate transactions that race for the alert's task; the losers' unique violations are
        // retried by AlertRaisedHandler.Configure and find the winner's task.
        await Task.WhenAll(Enumerable.Range(0, Copies).Select(_ => InvokeAsync(alert)));

        (await TaskApi.ScalarAsync(factory.Database, "select count(*) from care_tasks where alert_id = @id", alert.AlertId)).ShouldBe(1L);
    }

    [IntegrationFact]
    public async Task MissedMilestoneTask_CompletedByItsAssignee_PublishesTaskCompletedWithTheMilestone()
    {
        using var cora = factory.CreateClient(Personas.Cora);
        var milestoneId = Guid.CreateVersion7();
        var alert = Raised(Alerts.AlertSeverity.High) with
        {
            AlertType = Alerts.AlertType.MissedMilestone,
            RuleCode = null,
            RuleVersion = null,
            ObservationId = null,
            MilestoneId = milestoneId,
        };
        await InvokeAsync(alert);
        var task = (await TaskApi.ListAsync(cora, $"caseId={alert.CaseId}")).Items.ShouldHaveSingleItem();
        task.Type.ShouldBe(TaskType.MissedMilestoneFollowUp);
        task.MilestoneId.ShouldBe(milestoneId);

        var started = await TaskApi.ChangedAsync(cora, task, "start");
        var (completed, session) = await factory.TrackAsync(() => TaskApi.ChangedAsync(cora, started, "complete"));

        session.SentEvents<Published.TaskCompleted>().ShouldHaveSingleItem().ShouldBe(new Published.TaskCompleted(
            task.Id, alert.CaseId, SubjectUserIds.FromSubject(Personas.Cora.Subject), completed.CompletedAt!.Value, alert.AlertId, milestoneId));
    }

    [IntegrationFact]
    public async Task AlertBelowTheMinimumSeverity_CreatesNothing()
    {
        var alert = Raised(Alerts.AlertSeverity.Low);
        await using var scope = factory.Services.CreateAsyncScope();
        var creation = new AlertTaskCreation(
            Options.Create(new TaskOptions { MinimumAlertSeverity = AlertSeverity.Medium }),
            scope.ServiceProvider.GetRequiredService<CoordinationMetrics>());

        var outcome = await creation.CreateAsync(
            scope.ServiceProvider.GetRequiredService<CoordinationDbContext>(),
            AlertRaisedHandler.ToSourceAlert(alert).ShouldNotBeNull(),
            RaisedAt,
            CancellationToken);

        outcome.Decision.ShouldBe(AlertTaskDecision.BelowMinimumSeverity);
        outcome.Outgoing.ShouldBeEmpty();
        (await TaskApi.ScalarAsync(factory.Database, "select count(*) from care_tasks where alert_id = @id", alert.AlertId)).ShouldBe(0L);
    }

    public static TheoryData<string> BrokenAlerts => ["emptyCase", "missedMilestoneWithoutMilestone", "unknownSeverity"];

    [IntegrationTheory]
    [MemberData(nameof(BrokenAlerts))]
    public async Task AlertThatBreaksTheContract_IsRefusedAsNonTransient_AndCreatesNothing(string broken)
    {
        var alert = Raised(Alerts.AlertSeverity.High);
        alert = broken switch
        {
            "emptyCase" => alert with { CaseId = Guid.Empty },
            "missedMilestoneWithoutMilestone" => alert with { AlertType = Alerts.AlertType.MissedMilestone, MilestoneId = null },
            _ => alert with { Severity = (Alerts.AlertSeverity)42 },
        };

        await Should.ThrowAsync<NonTransientMessageException>(() => HandleAsync(alert, TestClock.Create(RaisedAt)));

        (await TaskApi.ScalarAsync(factory.Database, "select count(*) from care_tasks where alert_id = @id", alert.AlertId)).ShouldBe(0L);
    }

    private static Alerts.AlertRaised Raised(Alerts.AlertSeverity severity) =>
        new(Guid.CreateVersion7(), Guid.CreateVersion7(), Alerts.AlertType.Threshold, severity, RaisedAt, "threshold.oxygen-saturation", 1, Guid.CreateVersion7());

    /// <summary>Runs the handler directly, in a scope of its own, with an explicit clock.</summary>
    private async Task<OutgoingMessages> HandleAsync(Alerts.AlertRaised alert, TimeProvider clock)
    {
        await using var scope = factory.Services.CreateAsyncScope();
        return await AlertRaisedHandler.HandleAsync(
            alert,
            scope.ServiceProvider.GetRequiredService<CoordinationDbContext>(),
            scope.ServiceProvider.GetRequiredService<AlertTaskCreation>(),
            clock,
            NullLogger<AlertRaisedHandler>.Instance,
            CancellationToken);
    }

    /// <summary>Hands the event to Wolverine, as the subscription's listener does: the handler chain, its transaction and error policy.</summary>
    private async Task<bool> InvokeAsync(Alerts.AlertRaised alert)
    {
        await using var scope = factory.Services.CreateAsyncScope();
        await scope.ServiceProvider.GetRequiredService<IMessageBus>().InvokeAsync(alert, CancellationToken);
        return true;
    }
}
