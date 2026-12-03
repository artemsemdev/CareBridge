using Coordination.Domain.CareTasks;
using Coordination.Domain.Tests.Support;

namespace Coordination.Domain.Tests.CareTasks;

/// <summary>The SLA policy, the alert-to-task rules and the task type codes.</summary>
public sealed class PolicyTests
{
    [Fact]
    public void DefaultSla_IsOneFourTwentyFourAndSeventyTwoHours()
    {
        var sla = TaskSlaPolicy.Default;

        sla.For(TaskPriority.Urgent).ShouldBe(TimeSpan.FromHours(1));
        sla.For(TaskPriority.High).ShouldBe(TimeSpan.FromHours(4));
        sla.For(TaskPriority.Medium).ShouldBe(TimeSpan.FromHours(24));
        sla.For(TaskPriority.Low).ShouldBe(TimeSpan.FromHours(72));
        sla.IsValid.ShouldBeTrue();
        sla.DueAt(TaskPriority.High, Synthetic.Now).ShouldBe(Synthetic.Now.AddHours(4));
    }

    [Theory]
    [InlineData(0, 4, 24, 72)]
    [InlineData(-1, 4, 24, 72)]
    [InlineData(5, 4, 24, 72)]
    [InlineData(1, 25, 24, 72)]
    [InlineData(1, 4, 73, 72)]
    public void Sla_ThatIsNotPositiveAndMonotonic_IsInvalid(int urgent, int high, int medium, int low) =>
        new TaskSlaPolicy(TimeSpan.FromHours(urgent), TimeSpan.FromHours(high), TimeSpan.FromHours(medium), TimeSpan.FromHours(low))
            .IsValid.ShouldBeFalse();

    [Fact]
    public void Sla_ForAnUndefinedPriority_Throws() =>
        Should.Throw<ArgumentOutOfRangeException>(() => TaskSlaPolicy.Default.For((TaskPriority)9));

    [Theory]
    [InlineData(AlertSeverity.Low, AlertSeverity.Low, true)]
    [InlineData(AlertSeverity.Low, AlertSeverity.Medium, false)]
    [InlineData(AlertSeverity.Medium, AlertSeverity.Medium, true)]
    [InlineData(AlertSeverity.High, AlertSeverity.Medium, true)]
    [InlineData(AlertSeverity.High, AlertSeverity.Critical, false)]
    [InlineData(AlertSeverity.Critical, AlertSeverity.Critical, true)]
    public void CreatesTask_ForAnAlertAtLeastTheMinimumSeverity(AlertSeverity severity, AlertSeverity minimum, bool expected) =>
        AlertTaskPolicy.CreatesTask(severity, minimum).ShouldBe(expected);

    [Fact]
    public void PriorityFor_AnUndefinedSeverity_Throws() =>
        Should.Throw<ArgumentOutOfRangeException>(() => AlertTaskPolicy.PriorityFor((AlertSeverity)9));

    [Theory]
    [InlineData(AlertKind.Threshold, TaskType.AlertFollowUp)]
    [InlineData(AlertKind.Trend, TaskType.AlertFollowUp)]
    [InlineData(AlertKind.MissedMilestone, TaskType.MissedMilestoneFollowUp)]
    public void TypeFor_MapsTheAlertKind(AlertKind kind, TaskType type) => AlertTaskPolicy.TypeFor(kind).ShouldBe(type);

    [Fact]
    public void TitleFor_ATrendWithoutRule_SaysSo()
    {
        var alert = Synthetic.ThresholdAlert(AlertSeverity.Medium) with { Kind = AlertKind.Trend, RuleCode = null };

        AlertTaskPolicy.TitleFor(alert).ShouldBe("Review Medium trend alert: unknown rule");
        AlertTaskPolicy.DescriptionFor(alert).ShouldContain("(rule unknown)");
    }

    [Fact]
    public void TitleFor_ALongRuleCode_IsCutToTheLongestTitle()
    {
        var alert = Synthetic.ThresholdAlert() with { RuleCode = new string('r', 400) };

        AlertTaskPolicy.TitleFor(alert).Length.ShouldBe(CareTask.MaxTitleLength);
    }

    [Fact]
    public void DescriptionFor_NamesTheRaiseTimeAndTheRule_NeverAReading()
    {
        var description = AlertTaskPolicy.DescriptionFor(Synthetic.ThresholdAlert());

        description.ShouldContain("2026-01-15 09:20 UTC");
        description.ShouldContain("threshold.heart-rate");
        description.Length.ShouldBeLessThanOrEqualTo(CareTask.MaxDescriptionLength);
    }

    [Fact]
    public void PolicyMethods_RequireAnAlert()
    {
        Should.Throw<ArgumentNullException>(() => AlertTaskPolicy.TitleFor(null!));
        Should.Throw<ArgumentNullException>(() => AlertTaskPolicy.DescriptionFor(null!));
    }

    [Theory]
    [InlineData(TaskType.AlertFollowUp, "alert-follow-up")]
    [InlineData(TaskType.MissedMilestoneFollowUp, "missed-milestone-follow-up")]
    [InlineData(TaskType.Manual, "manual")]
    public void TaskTypeCodes_AreKebabCase(TaskType type, string code) => TaskTypeCodes.CodeOf(type).ShouldBe(code);

    [Fact]
    public void TaskTypeCodes_OfAnUndefinedType_Throws() =>
        Should.Throw<ArgumentOutOfRangeException>(() => TaskTypeCodes.CodeOf((TaskType)9));
}
