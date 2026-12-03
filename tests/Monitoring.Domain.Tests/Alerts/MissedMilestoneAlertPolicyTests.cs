using Monitoring.Domain.Alerts;
using Monitoring.Domain.Rules;
using Monitoring.Domain.Tests.Support;

namespace Monitoring.Domain.Tests.Alerts;

/// <summary>
/// How a missed care-plan milestone reads as an alert (#71): always High, titled with the milestone's code, described
/// with its due date and the time care-management marked it missed (in UTC), within the alert's length limits, and
/// accepted by <see cref="Alert.RaiseForMissedMilestone"/>.
/// </summary>
public sealed class MissedMilestoneAlertPolicyTests
{
    private static readonly DateOnly DueOn = new(2026, 12, 1);

    private static readonly DateTimeOffset MissedAt = new(2026, 12, 4, 6, 0, 0, TimeSpan.Zero);

    [Fact]
    public void Severity_IsHigh_LikeTheLegacyCareGapEngine_AndNeverEscalates()
    {
        MissedMilestoneAlertPolicy.Severity.ShouldBe(Severity.High);

        var alert = RaiseFor("follow-up-call-48h");

        alert.EscalationDueAt(TimeSpan.FromMinutes(15)).ShouldBeNull("only a Critical alert escalates");
    }

    [Fact]
    public void Title_NamesTheMilestoneCode() =>
        MissedMilestoneAlertPolicy.Title(" follow-up-call-48h ").ShouldBe("Missed care-plan milestone: follow-up-call-48h");

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("   ")]
    public void Title_WithoutACode_IsThePrefixAlone(string? code) =>
        MissedMilestoneAlertPolicy.Title(code).ShouldBe("Missed care-plan milestone");

    [Fact]
    public void Title_OfAnOverlongCode_IsCutAtTheAlertsLimit()
    {
        var title = MissedMilestoneAlertPolicy.Title(new string('a', 300));

        title.Length.ShouldBe(Alert.MaxTitleLength);
        title.ShouldStartWith("Missed care-plan milestone: aaa");
    }

    [Fact]
    public void Description_StatesTheDueDateAndWhenTheMilestoneWasMarkedMissed() =>
        MissedMilestoneAlertPolicy.Description("cardiology-follow-up", DueOn, MissedAt).ShouldBe(
            "Milestone cardiology-follow-up was due on 2026-12-01 and was neither completed nor skipped within its grace "
            + "period. Care management marked it missed on 2026-12-04 at 06:00 UTC.");

    [Fact]
    public void Description_WritesTheMissedTimeInUtc_WhateverItsOffset()
    {
        var newYorkEvening = new DateTimeOffset(2026, 12, 3, 22, 30, 0, TimeSpan.FromHours(-5));

        MissedMilestoneAlertPolicy.Description("thirty-day-review", DueOn, newYorkEvening)
            .ShouldEndWith("marked it missed on 2026-12-04 at 03:30 UTC.");
    }

    [Fact]
    public void Description_WithoutACode_NamesTheMilestoneGenerically() =>
        MissedMilestoneAlertPolicy.Description(" ", DueOn, MissedAt).ShouldStartWith("The milestone was due on 2026-12-01");

    [Fact]
    public void Description_OfAnOverlongCode_IsCutAtTheAlertsLimit() =>
        MissedMilestoneAlertPolicy.Description(new string('a', 1200), DueOn, MissedAt).Length.ShouldBe(Alert.MaxDescriptionLength);

    [Theory]
    [InlineData("follow-up-call-48h")]
    [InlineData("")]
    [InlineData("x")]
    public void TheAlertItPresents_IsAcceptedByTheDomain(string code)
    {
        var alert = RaiseFor(code);

        alert.Type.ShouldBe(AlertType.MissedMilestone);
        alert.Severity.ShouldBe(Severity.High);
        alert.Title.ShouldBe(MissedMilestoneAlertPolicy.Title(code));
        alert.Description.ShouldBe(MissedMilestoneAlertPolicy.Description(code, DueOn, MissedAt));
    }

    [Fact]
    public void TheAlertItPresents_OfAnOverlongCode_IsAcceptedByTheDomain() =>
        RaiseFor(new string('a', 1200)).Title.Length.ShouldBe(Alert.MaxTitleLength);

    private static Alert RaiseFor(string code) =>
        Alert.RaiseForMissedMilestone(
            Synthetic.CaseId,
            Guid.CreateVersion7(),
            MissedMilestoneAlertPolicy.Severity,
            MissedMilestoneAlertPolicy.Title(code),
            MissedMilestoneAlertPolicy.Description(code, DueOn, MissedAt),
            Synthetic.Now).ShouldSucceed();
}
