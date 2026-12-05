using CareBridge.BuildingBlocks.Messaging;
using CareBridge.BuildingBlocks.Testing.Auth;
using CareBridge.BuildingBlocks.Testing.Categories;
using Microsoft.Extensions.DependencyInjection;
using Notifications.Api.Features.Notify;
using Notifications.Api.Infrastructure.Persistence;
using Notifications.Api.Tests.Infrastructure;
using Notifications.Domain.Routing;
using Appointments = Coordination.Contracts;
using NotificationSent = Notifications.Contracts.NotificationSent;
using SentChannel = Notifications.Contracts.NotificationChannel;

namespace Notifications.Api.Tests.Features;

/// <summary>
/// The consumer of coordination's <c>appointment-missed</c> (#269), through the real host and database: the case's
/// coordinator gets one in-app notification that links to the case's appointments and carries no PHI, nobody else is
/// told, no e-mail is sent, and a copy of the event or copies handled at once still leave one notification. Events that
/// break the contract are refused as non-transient.
/// </summary>
[Collection(NotificationsApiTestGroup.Name)]
public sealed class AppointmentConsumerTests(NotificationsApiFactory factory)
{
    private static CancellationToken CancellationToken => TestContext.Current.CancellationToken;

    [IntegrationFact]
    public async Task AppointmentMissed_GivesCoraOneInAppNotification_LinkingToTheAppointments_AndPublishesNotificationSent()
    {
        using var cora = factory.CreateClient(Personas.Cora);
        var missed = InboxApi.Missed();

        var (_, session) = await factory.TrackAsync(() => InboxApi.InvokeAsync(factory, missed));

        var inApp = (await InboxApi.OfCaseAsync(cora, missed.CaseId)).ShouldHaveSingleItem();
        inApp.Kind.ShouldBe(NotificationKind.AppointmentMissed);
        inApp.AppointmentId.ShouldBe(missed.AppointmentId);
        inApp.AlertId.ShouldBeNull();
        inApp.Severity.ShouldBeNull();
        inApp.AlertType.ShouldBeNull();
        inApp.Subject.ShouldBe($"[CareBridge] Missed follow-up visit on case {missed.CaseId}");
        inApp.Body.ShouldContain("the patient did not come");
        inApp.Link.ShouldBe($"/cases/{missed.CaseId}?tab=appointments");
        inApp.IsRead.ShouldBeFalse();

        var sent = session.SentEvents<NotificationSent>().Where(@event => @event.CaseId == missed.CaseId).ShouldHaveSingleItem();
        sent.ShouldBe(new NotificationSent(inApp.Id, SentChannel.InApp, Personas.Cora.Subject, "appointment-missed", sent.SentAt, missed.CaseId, AlertId: null));
        (await CountAsync(missed.AppointmentId, "Email")).ShouldBe(0);
        factory.Email.SentFor(missed.CaseId).ShouldBeEmpty();
    }

    [IntegrationFact]
    public async Task AppointmentMissed_NotifiesOnlyTheCoordinator()
    {
        using var drLee = factory.CreateClient(Personas.DrLee);
        using var omar = factory.CreateClient(Personas.Omar);
        using var ava = factory.CreateClient(Personas.Ava);
        var missed = InboxApi.Missed();

        await factory.TrackAsync(() => InboxApi.InvokeAsync(factory, missed));

        (await InboxApi.OfCaseAsync(drLee, missed.CaseId)).ShouldBeEmpty();
        (await InboxApi.OfCaseAsync(omar, missed.CaseId)).ShouldBeEmpty();
        (await InboxApi.OfCaseAsync(ava, missed.CaseId)).ShouldBeEmpty();
        (await InboxApi.ScalarAsync(factory.Database, "select count(*) from notifications where source_id = @id", missed.AppointmentId)).ShouldBe(1);
    }

    [IntegrationFact]
    public async Task AppointmentMissed_NotCompletedInTime_IsNotifiedWithItsReason()
    {
        using var cora = factory.CreateClient(Personas.Cora);
        var missed = InboxApi.Missed() with { ReasonCode = "not-completed", AppointmentType = Appointments.AppointmentType.Specialist };

        await factory.TrackAsync(() => InboxApi.InvokeAsync(factory, missed));

        var inApp = (await InboxApi.OfCaseAsync(cora, missed.CaseId)).ShouldHaveSingleItem();
        inApp.Subject.ShouldBe($"[CareBridge] Missed specialist appointment on case {missed.CaseId}");
        inApp.Body.ShouldContain("not completed within its grace period");
    }

    [IntegrationFact]
    public async Task AppointmentMissed_DeliveredAgain_CreatesNothing_AndPublishesNothing()
    {
        using var cora = factory.CreateClient(Personas.Cora);
        var missed = InboxApi.Missed();
        await factory.TrackAsync(() => InboxApi.InvokeAsync(factory, missed));

        // A copy with a new message id: the durable inbox only knows ids, the unique source index knows the appointment.
        var (_, session) = await factory.TrackAsync(() => InboxApi.InvokeAsync(factory, missed));

        session.SentEvents().ShouldBeEmpty();
        (await InboxApi.OfCaseAsync(cora, missed.CaseId)).ShouldHaveSingleItem();
    }

    [IntegrationFact]
    public async Task AppointmentMissed_HandledConcurrently_EveryCopySucceeds_AndOneNotificationIsStored()
    {
        var missed = InboxApi.Missed();
        const int Copies = 6;

        // Separate scopes and transactions racing for the row; the losers' unique violations are retried by
        // AppointmentEventsHandler.Configure (Notifier.RetryLostRaces) and find the winner's row.
        await Task.WhenAll(Enumerable.Range(0, Copies).Select(_ => InboxApi.InvokeAsync(factory, missed)));

        (await CountAsync(missed.AppointmentId, "InApp")).ShouldBe(1);
    }

    [IntegrationTheory]
    [InlineData("empty case")]
    [InlineData("empty appointment")]
    [InlineData("malformed reason")]
    public async Task AppointmentMissed_ThatBreaksTheContract_IsRefusedAsNonTransient_AndCreatesNothing(string breach)
    {
        var missed = breach switch
        {
            "empty case" => InboxApi.Missed() with { CaseId = Guid.Empty },
            "empty appointment" => InboxApi.Missed() with { AppointmentId = Guid.Empty },
            _ => InboxApi.Missed() with { ReasonCode = "No Show!" },
        };

        await using var scope = factory.Services.CreateAsyncScope();
        await Should.ThrowAsync<NonTransientMessageException>(() => AppointmentEventsHandler.HandleAsync(
            missed,
            scope.ServiceProvider.GetRequiredService<NotificationsDbContext>(),
            scope.ServiceProvider.GetRequiredService<Notifier>(),
            TimeProvider.System,
            CancellationToken));

        (await InboxApi.ScalarAsync(factory.Database, "select count(*) from notifications where source_id = @id", missed.AppointmentId)).ShouldBe(0);
    }

    [Fact]
    public void AppointmentTypes_MapToTheDomain_AndUnknownValuesAreNonTransient()
    {
        foreach (var type in Enum.GetValues<Appointments.AppointmentType>())
        {
            AppointmentEventsHandler.ToDomain(type).ToString().ShouldBe(type.ToString());
        }

        Should.Throw<NonTransientMessageException>(() => AppointmentEventsHandler.ToDomain((Appointments.AppointmentType)42));
    }

    private Task<long> CountAsync(Guid appointmentId, string channel) =>
        InboxApi.ScalarAsync(factory.Database, $"select count(*) from notifications where source_id = @id and channel = '{channel}'", appointmentId);
}
