using Notifications.Domain.Delivery;
using Notifications.Domain.Tests.Support;
using static Notifications.Domain.Tests.Support.Synthetic;

namespace Notifications.Domain.Tests.Delivery;

public sealed class NotificationContentAndScheduleTests
{
    [Fact]
    public void Content_IsTrimmed()
    {
        var content = NotificationContent.Create("  Subject  ", "\nBody\n", "/alerts").ShouldSucceed();

        content.Subject.ShouldBe("Subject");
        content.Body.ShouldBe("Body");
        content.Link.ShouldBe("/alerts");
    }

    [Theory]
    [InlineData(null)]
    [InlineData("   ")]
    [InlineData("two\nlines")]
    [InlineData("two\rlines")]
    public void Content_WithABadSubject_IsRefused(string? subject) =>
        NotificationContent.Create(subject, "Body", "/alerts").ShouldFailOn("subject");

    [Fact]
    public void Content_WithTooLongParts_IsRefused()
    {
        NotificationContent.Create(new string('s', NotificationContent.MaxSubjectLength + 1), "Body", "/alerts").ShouldFailOn("subject");
        NotificationContent.Create("Subject", new string('b', NotificationContent.MaxBodyLength + 1), "/alerts").ShouldFailOn("body");
        NotificationContent.Create("Subject", null, "/alerts").ShouldFailOn("body");
        NotificationContent.Create("Subject", "Body", "/" + new string('l', NotificationContent.MaxLinkLength)).ShouldFailOn("link");
    }

    [Theory]
    [InlineData(null)]
    [InlineData("alerts")]
    [InlineData("https://example.com/alerts")]
    [InlineData("//example.com/alerts")]
    public void Content_WithALinkThatIsNotSiteRelative_IsRefused(string? link) =>
        NotificationContent.Create("Subject", "Body", link).ShouldFailOn("link");

    [Fact]
    public void Schedule_GivesTheNextAttempt_UntilTheDelaysRunOut()
    {
        var schedule = Schedule(10, 60, 300);

        schedule.MaxAttempts.ShouldBe(4);
        schedule.Delays.ShouldBe([TimeSpan.FromSeconds(10), TimeSpan.FromSeconds(60), TimeSpan.FromSeconds(300)]);
        schedule.NextAttemptAt(1, Now).ShouldBe(Now.AddSeconds(10));
        schedule.NextAttemptAt(3, Now).ShouldBe(Now.AddSeconds(300));
        schedule.NextAttemptAt(4, Now).ShouldBeNull();
        Should.Throw<ArgumentOutOfRangeException>(() => schedule.NextAttemptAt(0, Now));
    }

    [Fact]
    public void Schedule_WithoutDelays_TriesOnce()
    {
        var schedule = Schedule();

        schedule.MaxAttempts.ShouldBe(1);
        schedule.NextAttemptAt(1, Now).ShouldBeNull();
    }

    [Fact]
    public void Schedule_OutOfBounds_IsRefused()
    {
        EmailRetrySchedule.Create([TimeSpan.Zero]).ShouldFailOn("retryDelays");
        EmailRetrySchedule.Create([TimeSpan.FromDays(2)]).ShouldFailOn("retryDelays");
        EmailRetrySchedule.Create(Enumerable.Repeat(TimeSpan.FromSeconds(1), EmailRetrySchedule.MaxRetries + 1)).ShouldFailOn("retryDelays");
        Should.Throw<ArgumentNullException>(() => EmailRetrySchedule.Create(null!));
    }
}
