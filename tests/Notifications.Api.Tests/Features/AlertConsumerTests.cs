using CareBridge.BuildingBlocks.Messaging;
using CareBridge.BuildingBlocks.Testing.Auth;
using CareBridge.BuildingBlocks.Testing.Categories;
using CareBridge.BuildingBlocks.Testing.Waiting;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;
using Notifications.Api.Features.DeliverEmail;
using Notifications.Api.Features.Notify;
using Notifications.Api.Infrastructure.Persistence;
using Notifications.Api.Tests.Infrastructure;
using Notifications.Domain.Routing;
using Alerts = Monitoring.Contracts;
using DeliveryStatus = Notifications.Domain.Delivery.DeliveryStatus;
using NotificationSent = Notifications.Contracts.NotificationSent;
using SentChannel = Notifications.Contracts.NotificationChannel;

namespace Notifications.Api.Tests.Features;

/// <summary>
/// The consumer of monitoring's alert events, through the real host and database with the recording e-mail provider:
/// routing by severity and kind, one notification per recipient and channel however often an event arrives, the
/// <c>notification-sent</c> events, and refused events.
/// </summary>
[Collection(NotificationsApiTestGroup.Name)]
public sealed class AlertConsumerTests(NotificationsApiFactory factory)
{
    private static readonly TimeSpan EmailTimeout = TimeSpan.FromSeconds(30);

    private static CancellationToken CancellationToken => TestContext.Current.CancellationToken;

    [IntegrationFact]
    public async Task CriticalAlertRaised_GivesCoraAnInAppNotification_AndAnEmail_AndPublishesNotificationSentForBoth()
    {
        using var cora = factory.CreateClient(Personas.Cora);
        var raised = InboxApi.Raised(Alerts.AlertSeverity.Critical);

        var (_, session) = await factory.TrackAsync(() => InboxApi.InvokeAsync(factory, raised));

        var inApp = (await InboxApi.OfCaseAsync(cora, raised.CaseId)).ShouldHaveSingleItem();
        inApp.Kind.ShouldBe(NotificationKind.AlertRaised);
        inApp.AlertId.ShouldBe(raised.AlertId);
        inApp.Severity.ShouldBe(Severity.Critical);
        inApp.AlertType.ShouldBe(AlertType.Threshold);
        inApp.Subject.ShouldBe($"[CareBridge] Critical alert on case {raised.CaseId}");
        inApp.Link.ShouldBe($"/alerts?caseId={raised.CaseId}");
        inApp.IsRead.ShouldBeFalse();

        var email = (await WaitForEmailsAsync(raised.CaseId, 1)).ShouldHaveSingleItem();
        email.To.ShouldBe("cora@example.com");
        email.Subject.ShouldBe(inApp.Subject);
        email.TextBody.ShouldContain($"https://localhost:7100/alerts?caseId={raised.CaseId}");

        var sent = session.SentEvents<NotificationSent>();
        sent.ShouldContain(@event => @event.NotificationId == inApp.Id && @event.Channel == SentChannel.InApp
            && @event.RecipientUserKey == Personas.Cora.Subject && @event.TemplateCode == "alert-raised"
            && @event.CaseId == raised.CaseId && @event.AlertId == raised.AlertId);
        sent.ShouldContain(@event => @event.NotificationId == email.NotificationId && @event.Channel == SentChannel.Email);
        (await StatusOfAsync(email.NotificationId)).ShouldBe(nameof(DeliveryStatus.Sent));
    }

    [IntegrationTheory]
    [InlineData(Alerts.AlertSeverity.Medium)]
    [InlineData(Alerts.AlertSeverity.Low)]
    public async Task MediumOrLowAlertRaised_GivesCoraAnInAppNotificationOnly(Alerts.AlertSeverity severity)
    {
        using var cora = factory.CreateClient(Personas.Cora);
        var raised = InboxApi.Raised(severity);

        var (_, session) = await factory.TrackAsync(() => InboxApi.InvokeAsync(factory, raised));

        (await InboxApi.OfCaseAsync(cora, raised.CaseId)).ShouldHaveSingleItem();
        (await CountAsync(raised.AlertId, "Email")).ShouldBe(0);
        factory.Email.SentFor(raised.CaseId).ShouldBeEmpty();
        // Only this case's events: the tracked session also sees what the host sends meanwhile for other tests.
        session.SentEvents<NotificationSent>().Where(@event => @event.CaseId == raised.CaseId)
            .ShouldHaveSingleItem().Channel.ShouldBe(SentChannel.InApp);
    }

    [IntegrationFact]
    public async Task AlertEscalated_NotifiesTheClinicianAndTheOpsManager_InAppAndByEmail_NotCora()
    {
        using var cora = factory.CreateClient(Personas.Cora);
        using var drLee = factory.CreateClient(Personas.DrLee);
        using var omar = factory.CreateClient(Personas.Omar);
        var escalated = InboxApi.Escalated();

        await factory.TrackAsync(() => InboxApi.InvokeAsync(factory, escalated));

        var forDrLee = (await InboxApi.OfCaseAsync(drLee, escalated.CaseId)).ShouldHaveSingleItem();
        forDrLee.Kind.ShouldBe(NotificationKind.AlertEscalated);
        forDrLee.Subject.ShouldBe($"[CareBridge] Escalated: Critical alert on case {escalated.CaseId} not acknowledged");
        (await InboxApi.OfCaseAsync(omar, escalated.CaseId)).ShouldHaveSingleItem();
        (await InboxApi.OfCaseAsync(cora, escalated.CaseId)).ShouldBeEmpty();
        (await WaitForEmailsAsync(escalated.CaseId, 2)).Select(email => email.To).Order(StringComparer.Ordinal)
            .ShouldBe(["dr.lee@example.com", "omar@example.com"]);
    }

    [IntegrationFact]
    public async Task AlertRaised_DeliveredAgain_CreatesNothing_SendsNoSecondEmail_AndPublishesNothing()
    {
        using var cora = factory.CreateClient(Personas.Cora);
        var raised = InboxApi.Raised(Alerts.AlertSeverity.High);
        await factory.TrackAsync(() => InboxApi.InvokeAsync(factory, raised));
        await WaitForEmailsAsync(raised.CaseId, 1);

        // A copy with a new message id, as a producer that published twice would send it; the inbox only knows ids.
        var (_, session) = await factory.TrackAsync(() => InboxApi.InvokeAsync(factory, raised));

        session.SentEvents().ShouldBeEmpty();
        (await InboxApi.OfCaseAsync(cora, raised.CaseId)).ShouldHaveSingleItem();
        (await CountAsync(raised.AlertId, "Email")).ShouldBe(1);
        factory.Email.SentFor(raised.CaseId).ShouldHaveSingleItem();
    }

    [IntegrationFact]
    public async Task AlertRaised_HandledConcurrently_EveryCopySucceeds_AndOneNotificationPerChannelIsStored()
    {
        var raised = InboxApi.Raised(Alerts.AlertSeverity.Critical);
        const int Copies = 6;

        // Separate scopes, so separate transactions that race for the rows; the losers' unique violations are retried by
        // AlertEventsHandler.Configure and find the winner's rows.
        await Task.WhenAll(Enumerable.Range(0, Copies).Select(_ => InboxApi.InvokeAsync(factory, raised)));

        (await CountAsync(raised.AlertId, "InApp")).ShouldBe(1);
        (await CountAsync(raised.AlertId, "Email")).ShouldBe(1);
        (await WaitForEmailsAsync(raised.CaseId, 1)).ShouldHaveSingleItem();
    }

    [IntegrationFact]
    public async Task AlertRaised_AndEscalated_OfTheSameAlert_AreSeparateNotifications()
    {
        var raised = InboxApi.Raised(Alerts.AlertSeverity.Critical);
        var escalated = new Alerts.AlertEscalated(raised.AlertId, raised.CaseId, raised.AlertType, raised.Severity, raised.RaisedAt, raised.RaisedAt.AddMinutes(15), raised.RuleCode);

        await InboxApi.InvokeAsync(factory, raised);
        await InboxApi.InvokeAsync(factory, escalated);

        (await InboxApi.ScalarAsync(factory.Database, "select count(*) from notifications where alert_id = @id", raised.AlertId)).ShouldBe(6, "Cora twice, Dr. Lee twice, Omar twice");
    }

    [IntegrationFact]
    public async Task AlertRaised_WithAnEmptyCaseId_IsRefusedAsNonTransient_AndCreatesNothing()
    {
        var raised = InboxApi.Raised(Alerts.AlertSeverity.Critical) with { CaseId = Guid.Empty };

        await using var scope = factory.Services.CreateAsyncScope();
        await Should.ThrowAsync<NonTransientMessageException>(() => AlertEventsHandler.HandleAsync(
            raised,
            scope.ServiceProvider.GetRequiredService<NotificationsDbContext>(),
            scope.ServiceProvider.GetRequiredService<AlertNotifier>(),
            TimeProvider.System,
            NullLogger<AlertEventsHandler>.Instance,
            CancellationToken));

        (await InboxApi.ScalarAsync(factory.Database, "select count(*) from notifications where alert_id = @id", raised.AlertId)).ShouldBe(0);
    }

    [Fact]
    public void ContractEnums_MapToTheDomain_AndUnknownValuesAreNonTransient()
    {
        foreach (var severity in Enum.GetValues<Alerts.AlertSeverity>())
        {
            AlertEventsHandler.ToDomain(severity).ToString().ShouldBe(severity.ToString());
        }

        foreach (var type in Enum.GetValues<Alerts.AlertType>())
        {
            AlertEventsHandler.ToDomain(type).ToString().ShouldBe(type.ToString());
        }

        Should.Throw<NonTransientMessageException>(() => AlertEventsHandler.ToDomain((Alerts.AlertSeverity)42));
        Should.Throw<NonTransientMessageException>(() => AlertEventsHandler.ToDomain((Alerts.AlertType)42));
    }

    [Fact]
    public void EmailDeliveryQueue_RoutesTheCommandToTheDurableLocalQueue() =>
        EmailDeliveryQueue.Name.ShouldBe("email-delivery");

    private async Task<IReadOnlyList<Notifications.Api.Infrastructure.Email.EmailMessage>> WaitForEmailsAsync(Guid caseId, int count) =>
        await Eventually.ReturnsAsync(
            _ => Task.FromResult(factory.Email.SentFor(caseId)),
            emails => emails.Count >= count,
            EmailTimeout,
            $"the case should have {count} e-mail(s)",
            cancellationToken: CancellationToken);

    private Task<long> CountAsync(Guid alertId, string channel) =>
        InboxApi.ScalarAsync(factory.Database, $"select count(*) from notifications where alert_id = @id and channel = '{channel}'", alertId);

    private async Task<string> StatusOfAsync(Guid notificationId)
    {
        await using var connection = await factory.Database.OpenConnectionAsync(CancellationToken);
        await using var command = new Npgsql.NpgsqlCommand("select status from notifications where id = @id", connection);
        command.Parameters.AddWithValue("id", notificationId);
        return (string)(await command.ExecuteScalarAsync(CancellationToken))!;
    }
}
