using Notifications.Domain.Common;
using Notifications.Domain.Delivery;
using Notifications.Domain.Routing;
using Notifications.Domain.Tests.Support;
using static Notifications.Domain.Tests.Support.Synthetic;

namespace Notifications.Domain.Tests.Delivery;

public sealed class NotificationTests
{
    [Fact]
    public void Create_InApp_IsDeliveredAtOnce_AndRaisesNotificationDelivered()
    {
        var trigger = Raised(Severity.Critical);

        var notification = InApp(trigger);

        notification.Id.Version.ShouldBe(7);
        notification.RecipientKey.ShouldBe(Cora);
        notification.Channel.ShouldBe(NotificationChannel.InApp);
        notification.EmailAddress.ShouldBeNull();
        notification.Kind.ShouldBe(NotificationKind.AlertRaised);
        notification.AlertId.ShouldBe(trigger.AlertId);
        notification.CaseId.ShouldBe(trigger.CaseId);
        notification.Severity.ShouldBe(Severity.Critical);
        notification.AlertType.ShouldBe(AlertType.Threshold);
        notification.Subject.ShouldBe("[CareBridge] Critical alert");
        notification.Body.ShouldBe("Critical threshold alert raised.");
        notification.Link.ShouldBe("/alerts?caseId=1");
        notification.CreatedAt.ShouldBe(Now);
        notification.Status.ShouldBe(DeliveryStatus.Sent);
        notification.SentAt.ShouldBe(Now);
        notification.IsRead.ShouldBeFalse();
        notification.DequeueDomainEvents().ShouldBe([new NotificationDelivered(notification.Id, Now)]);
        notification.DomainEvents.ShouldBeEmpty();
    }

    [Fact]
    public void Create_OfAMissedAppointment_IsAboutTheAppointment_WithoutSeverityOrAlertType()
    {
        var trigger = Missed();

        var notification = InApp(trigger);

        notification.Kind.ShouldBe(NotificationKind.AppointmentMissed);
        notification.SourceId.ShouldBe(trigger.AppointmentId);
        notification.AppointmentId.ShouldBe(trigger.AppointmentId);
        notification.AlertId.ShouldBeNull();
        notification.CaseId.ShouldBe(trigger.CaseId);
        notification.Severity.ShouldBeNull();
        notification.AlertType.ShouldBeNull();
        notification.Status.ShouldBe(DeliveryStatus.Sent);
        notification.DequeueDomainEvents().ShouldBe([new NotificationDelivered(notification.Id, Now)]);
    }

    [Fact]
    public void Create_OfAnAlert_HasNoAppointment()
    {
        var trigger = Raised(Severity.Low);

        var notification = InApp(trigger);

        notification.SourceId.ShouldBe(trigger.AlertId);
        notification.AppointmentId.ShouldBeNull();
    }

    [Fact]
    public void Triggers_KeepTheirIdAndTheSourceIdOneValue_WhenCopied()
    {
        var alertId = Guid.CreateVersion7(Now);
        var appointmentId = Guid.CreateVersion7(Now);

        var alert = Raised(Severity.High) with { AlertId = alertId };
        var missed = Missed() with { AppointmentId = appointmentId, MissedAt = Now.AddHours(1) };

        alert.SourceId.ShouldBe(alertId);
        missed.SourceId.ShouldBe(appointmentId);
        missed.OccurredAt.ShouldBe(Now.AddHours(1));
        missed.Kind.ShouldBe(NotificationKind.AppointmentMissed);
    }

    [Fact]
    public void Create_OfAMissedAppointment_WithEmptyIdsOrAMalformedReason_IsRefused()
    {
        var delivery = new RoutedDelivery(Cora, NotificationChannel.InApp, null);

        Notification.Create(delivery, Missed() with { AppointmentId = Guid.Empty }, Content(), Now).ShouldFailOn("appointmentId");
        Notification.Create(delivery, Missed() with { CaseId = Guid.Empty }, Content(), Now).ShouldFailOn("caseId");
        Notification.Create(delivery, Missed("No Show"), Content(), Now).ShouldFailOn("reasonCode");
        Notification.Create(delivery, Missed("rescheduled-by-clinic"), Content(), Now).ShouldSucceed();
    }

    [Fact]
    public void Create_OfAnAlertTriggerWithAKindThatIsNotAboutAnAlert_IsRefused()
    {
        var delivery = new RoutedDelivery(Cora, NotificationChannel.InApp, null);

        Notification.Create(delivery, Raised(Severity.High) with { Kind = NotificationKind.AppointmentMissed }, Content(), Now).ShouldFailOn("kind");
    }

    [Fact]
    public void Create_Email_IsPending_AndRaisesNothing()
    {
        var notification = Email();

        notification.Status.ShouldBe(DeliveryStatus.Pending);
        notification.EmailAddress.ShouldBe("cora@example.com");
        notification.SentAt.ShouldBeNull();
        notification.FailedAttempts.ShouldBe(0);
        notification.DomainEvents.ShouldBeEmpty();
    }

    [Theory]
    [InlineData("", NotificationChannel.InApp, null, "recipientKey")]
    [InlineData(Cora, NotificationChannel.InApp, "cora@example.com", "emailAddress")]
    [InlineData(Cora, NotificationChannel.Email, null, "emailAddress")]
    [InlineData(Cora, NotificationChannel.Email, " ", "emailAddress")]
    [InlineData(Cora, (NotificationChannel)42, null, "channel")]
    public void Create_WithAnInvalidDelivery_IsRefused(string key, NotificationChannel channel, string? address, string field) =>
        Notification.Create(new RoutedDelivery(key, channel, address), Raised(Severity.High), Content(), Now).ShouldFailOn(field);

    [Fact]
    public void Create_WithATooLongRecipientKeyOrAddress_IsRefused()
    {
        Notification.Create(new RoutedDelivery(new string('k', RoutingPolicy.MaxUserKeyLength + 1), NotificationChannel.InApp, null), Raised(Severity.High), Content(), Now)
            .ShouldFailOn("recipientKey");
        Notification.Create(new RoutedDelivery(Cora, NotificationChannel.Email, new string('a', RoutingPolicy.MaxEmailAddressLength) + "@example.com"), Raised(Severity.High), Content(), Now)
            .ShouldFailOn("emailAddress");
    }

    [Fact]
    public void Create_WithEmptyIds_IsRefused()
    {
        var delivery = new RoutedDelivery(Cora, NotificationChannel.InApp, null);

        Notification.Create(delivery, Raised(Severity.High) with { AlertId = Guid.Empty }, Content(), Now).ShouldFailOn("alertId");
        Notification.Create(delivery, Raised(Severity.High) with { CaseId = Guid.Empty }, Content(), Now).ShouldFailOn("caseId");
    }

    [Fact]
    public void Create_WithNulls_Throws()
    {
        var delivery = new RoutedDelivery(Cora, NotificationChannel.InApp, null);

        Should.Throw<ArgumentNullException>(() => Notification.Create(null!, Raised(Severity.High), Content(), Now));
        Should.Throw<ArgumentNullException>(() => Notification.Create(delivery, null!, Content(), Now));
        Should.Throw<ArgumentNullException>(() => Notification.Create(delivery, Raised(Severity.High), null!, Now));
    }

    [Fact]
    public void MarkSent_PendingEmail_SendsIt_AndRaisesNotificationDelivered()
    {
        var notification = Email();
        var sentAt = Now.AddSeconds(2);

        notification.MarkSent(sentAt).ShouldSucceed().ShouldBe(new Transition<DeliveryStatus>(DeliveryStatus.Pending, DeliveryStatus.Sent));

        notification.Status.ShouldBe(DeliveryStatus.Sent);
        notification.SentAt.ShouldBe(sentAt);
        notification.DequeueDomainEvents().ShouldBe([new NotificationDelivered(notification.Id, sentAt)]);
    }

    [Fact]
    public void MarkSent_Twice_OrOnInApp_IsAnInvalidTransition()
    {
        var email = Email();
        email.MarkSent(Now).ShouldSucceed();

        email.MarkSent(Now).Error.ShouldBeOfType<DomainError.InvalidTransition>().ShouldBe(
            new DomainError.InvalidTransition(nameof(Notification), email.Id, "Email Sent", "MarkSent"));
        InApp().MarkSent(Now).Error.ShouldBeOfType<DomainError.InvalidTransition>().From.ShouldBe("InApp Sent");
    }

    [Fact]
    public void RecordFailedAttempt_FollowsTheSchedule_ThenGivesUp()
    {
        var notification = Email();
        var schedule = Schedule(10, 60);

        notification.RecordFailedAttempt(Now, schedule).ShouldSucceed().ShouldBe(new FailedAttempt(1, Now.AddSeconds(10)));
        notification.Status.ShouldBe(DeliveryStatus.Pending);
        notification.RecordFailedAttempt(Now.AddSeconds(10), schedule).ShouldSucceed().ShouldBe(new FailedAttempt(2, Now.AddSeconds(70)));
        notification.RecordFailedAttempt(Now.AddSeconds(70), schedule).ShouldSucceed().ShouldBe(new FailedAttempt(3, null));

        notification.Status.ShouldBe(DeliveryStatus.Failed);
        notification.FailedAttempts.ShouldBe(3);
        notification.LastFailedAt.ShouldBe(Now.AddSeconds(70));
        notification.DomainEvents.ShouldBeEmpty();
        notification.RecordFailedAttempt(Now.AddSeconds(80), schedule).Error.ShouldBeOfType<DomainError.InvalidTransition>();
        notification.MarkSent(Now.AddSeconds(80)).Error.ShouldBeOfType<DomainError.InvalidTransition>();
    }

    [Fact]
    public void RecordFailedAttempt_OnInApp_IsAnInvalidTransition_AndNeedsASchedule()
    {
        InApp().RecordFailedAttempt(Now, Schedule(10)).Error.ShouldBeOfType<DomainError.InvalidTransition>().Action.ShouldBe("RecordFailedAttempt");
        Should.Throw<ArgumentNullException>(() => Email().RecordFailedAttempt(Now, null!));
    }

    [Fact]
    public void MarkRead_IsIdempotent_AndKeepsTheFirstReadTime()
    {
        var notification = InApp();

        notification.MarkRead(Now.AddMinutes(1)).ShouldSucceed().ShouldBe(ReadChange.MarkedRead);
        notification.MarkRead(Now.AddMinutes(2)).ShouldSucceed().ShouldBe(ReadChange.AlreadyRead);

        notification.ReadAt.ShouldBe(Now.AddMinutes(1));
        notification.IsRead.ShouldBeTrue();
    }

    [Fact]
    public void MarkRead_OnEmail_IsAnInvalidTransition()
    {
        var email = Email();

        email.MarkRead(Now).Error.ShouldBeOfType<DomainError.InvalidTransition>().Action.ShouldBe("MarkRead");
        email.ReadAt.ShouldBeNull();
    }
}
