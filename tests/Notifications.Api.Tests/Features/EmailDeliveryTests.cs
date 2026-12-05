using CareBridge.BuildingBlocks.Testing.Auth;
using CareBridge.BuildingBlocks.Testing.Categories;
using CareBridge.BuildingBlocks.Testing.Waiting;
using Microsoft.Extensions.DependencyInjection;
using Notifications.Api.Features.DeliverEmail;
using Notifications.Api.Tests.Infrastructure;
using Notifications.Contracts;
using Alerts = Monitoring.Contracts;

namespace Notifications.Api.Tests.Features;

/// <summary>
/// The e-mail channel's attempts from the durable local queue, with the recording provider: a failing provider never
/// loses or delays the in-app notification, a failed attempt is recorded and scheduled again, and the schedule ends in
/// <c>Failed</c>; an attempt for a notification that is not pending sends nothing.
/// </summary>
[Collection(NotificationsApiTestGroup.Name)]
public sealed class EmailDeliveryTests(NotificationsApiFactory factory)
{
    private static CancellationToken CancellationToken => TestContext.Current.CancellationToken;

    [IntegrationFact]
    public async Task FailingProvider_KeepsTheInAppNotification_RecordsTheAttempt_AndSchedulesTheRetry()
    {
        using var cora = factory.CreateClient(Personas.Cora);
        var raised = InboxApi.Raised(Alerts.AlertSeverity.Critical);
        factory.Email.FailFor(raised.CaseId);

        var (_, session) = await factory.TrackAsync(() => InboxApi.InvokeAsync(factory, raised));

        (await InboxApi.OfCaseAsync(cora, raised.CaseId)).ShouldHaveSingleItem();
        // Only this case's events: the tracked session also sees what the host sends meanwhile for other tests, such
        // as a scheduled e-mail retry or an escalation's e-mail.
        session.SentEvents<NotificationSent>().Where(@event => @event.CaseId == raised.CaseId)
            .ShouldHaveSingleItem().Channel.ShouldBe(NotificationChannel.InApp);
        var emailId = await EmailIdAsync(raised.AlertId);
        await Eventually.UntilAsync(
            async _ => await InboxApi.ScalarAsync(factory.Database, "select failed_attempts from notifications where id = @id", emailId) == 1,
            TimeSpan.FromSeconds(30),
            "the first attempt is recorded",
            cancellationToken: CancellationToken);
        (await InboxApi.ScalarAsync(factory.Database, "select count(*) from notifications where id = @id and status = 'Pending' and last_failed_at is not null", emailId))
            .ShouldBe(1);
        (await InboxApi.ScalarAsync(
            factory.Database,
            "select count(*) from wolverine.wolverine_incoming_envelopes where status = 'Scheduled' and position(convert_to(@id::text, 'UTF8') in body) > 0",
            emailId)).ShouldBe(1, "the retry waits in the message store");
    }

    [IntegrationFact]
    public async Task FailingEveryAttempt_GivesUp_AfterTheSchedule()
    {
        var raised = InboxApi.Raised(Alerts.AlertSeverity.High);
        factory.Email.FailFor(raised.CaseId);
        await factory.TrackAsync(() => InboxApi.InvokeAsync(factory, raised));
        var emailId = await EmailIdAsync(raised.AlertId);
        await Eventually.UntilAsync(
            async _ => await InboxApi.ScalarAsync(factory.Database, "select failed_attempts from notifications where id = @id", emailId) == 1,
            TimeSpan.FromSeconds(30),
            "the first attempt is recorded",
            cancellationToken: CancellationToken);

        // Attempts 2 to 5 (the default schedule has four retries), run directly instead of waiting minutes for them.
        var outcomes = new List<EmailAttemptKind>();
        for (var attempt = 2; attempt <= 6; attempt++)
        {
            outcomes.Add((await DispatchAsync(emailId)).Kind);
        }

        outcomes.ShouldBe([EmailAttemptKind.Retry, EmailAttemptKind.Retry, EmailAttemptKind.Retry, EmailAttemptKind.GaveUp, EmailAttemptKind.Skipped]);
        (await InboxApi.ScalarAsync(factory.Database, "select count(*) from notifications where id = @id and status = 'Failed' and failed_attempts = 5", emailId))
            .ShouldBe(1);
        (await InboxApi.ScalarAsync(factory.Database, "select count(*) from notifications where source_id = @id and channel = 'InApp' and status = 'Sent'", raised.AlertId))
            .ShouldBe(1, "the in-app notification is not affected");
        factory.Email.SentFor(raised.CaseId).ShouldBeEmpty();
    }

    [IntegrationFact]
    public async Task Dispatch_OfASentOrUnknownNotification_SendsNothing()
    {
        var raised = InboxApi.Raised(Alerts.AlertSeverity.Critical);
        await factory.TrackAsync(() => InboxApi.InvokeAsync(factory, raised));
        var emailId = await EmailIdAsync(raised.AlertId);
        await Eventually.UntilAsync(
            _ => Task.FromResult(factory.Email.SentFor(raised.CaseId).Count == 1),
            TimeSpan.FromSeconds(30),
            "the e-mail is sent",
            cancellationToken: CancellationToken);
        var inAppId = (await InboxApi.OfCaseAsync(factory.CreateClient(Personas.Cora), raised.CaseId)).ShouldHaveSingleItem().Id;

        (await DispatchAsync(emailId)).ShouldBe(EmailAttempt.Skipped);
        (await DispatchAsync(inAppId)).ShouldBe(EmailAttempt.Skipped);
        (await DispatchAsync(Guid.CreateVersion7())).ShouldBe(EmailAttempt.Skipped);
        factory.Email.AttemptsOf(emailId).ShouldBe(1);
    }

    private async Task<EmailAttempt> DispatchAsync(Guid notificationId)
    {
        await using var scope = factory.Services.CreateAsyncScope();
        return await scope.ServiceProvider.GetRequiredService<EmailDispatcher>().DispatchAsync(notificationId, () => DateTimeOffset.UtcNow, CancellationToken);
    }

    private async Task<Guid> EmailIdAsync(Guid alertId)
    {
        await using var connection = await factory.Database.OpenConnectionAsync(CancellationToken);
        await using var command = new Npgsql.NpgsqlCommand("select id from notifications where source_id = @id and channel = 'Email'", connection);
        command.Parameters.AddWithValue("id", alertId);
        return (Guid)(await command.ExecuteScalarAsync(CancellationToken))!;
    }
}
