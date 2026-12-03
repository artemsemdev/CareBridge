using CareManagement.Domain.CarePlans;
using CareManagement.Domain.Common;
using CareManagement.Domain.Tests.Support;
using static CareManagement.Domain.Tests.Support.Synthetic;

namespace CareManagement.Domain.Tests.CarePlans;

public sealed class MilestoneDefinitionTests
{
    [Fact]
    public void Create_Valid_ReturnsTrimmedDefinition()
    {
        var dueDate = new DateOnly(2026, 1, 16);

        var definition = MilestoneDefinition.Create(" follow-up-call ", "  Follow-up call within 48 hours ", MilestoneKind.PhoneCall, dueDate)
            .ShouldSucceed();

        definition.ShouldSatisfyAllConditions(
            () => definition.Code.ShouldBe("follow-up-call"),
            () => definition.Title.ShouldBe("Follow-up call within 48 hours"),
            () => definition.Kind.ShouldBe(MilestoneKind.PhoneCall),
            () => definition.DueDate.ShouldBe(dueDate));
    }

    [Theory]
    [InlineData(0, "2026-01-14")]
    [InlineData(2, "2026-01-16")]
    [InlineData(MilestoneDefinition.MaxDaysAfterDischarge, "2027-01-14")]
    public void DueAfterDischarge_ComputesTheDueDateFromTheDischargeDate(int days, string expected)
    {
        var definition = MilestoneDefinition.DueAfterDischarge("follow-up-call", "Follow-up call", MilestoneKind.PhoneCall, Discharge, days)
            .ShouldSucceed();

        definition.DueDate.ShouldBe(DateOnly.Parse(expected, System.Globalization.CultureInfo.InvariantCulture));
    }

    [Theory]
    [InlineData(-1)]
    [InlineData(MilestoneDefinition.MaxDaysAfterDischarge + 1)]
    public void DueAfterDischarge_OffsetOutOfRange_ReturnsValidationFailed(int days)
    {
        MilestoneDefinition.DueAfterDischarge("follow-up-call", "Follow-up call", MilestoneKind.PhoneCall, Discharge, days)
            .ShouldFailWith<DomainError.ValidationFailed>().Field.ShouldBe("dueAfterDays");
    }

    [Theory]
    [InlineData("Follow-Up", "Title", "milestoneCode")]
    [InlineData("", "Title", "milestoneCode")]
    [InlineData("follow-up", "", "milestoneTitle")]
    [InlineData("follow-up", "   ", "milestoneTitle")]
    [InlineData("follow-up", null, "milestoneTitle")]
    public void Create_Invalid_ReturnsValidationFailedForTheField(string code, string? title, string field)
    {
        MilestoneDefinition.Create(code, title, MilestoneKind.Other, Synthetic.DischargedOn)
            .ShouldFailWith<DomainError.ValidationFailed>().Field.ShouldBe(field);
    }

    [Fact]
    public void Create_TooLongTitle_ReturnsValidationFailed()
    {
        var title = new string('x', MilestoneDefinition.MaxTitleLength + 1);

        MilestoneDefinition.Create("follow-up", title, MilestoneKind.Other, DischargedOn)
            .ShouldFailWith<DomainError.ValidationFailed>().Field.ShouldBe("milestoneTitle");
    }

    [Fact]
    public void Create_UndefinedKind_ReturnsValidationFailed()
    {
        MilestoneDefinition.Create("follow-up", "Follow-up", (MilestoneKind)99, DischargedOn)
            .ShouldFailWith<DomainError.ValidationFailed>().Field.ShouldBe("milestoneKind");
    }
}
