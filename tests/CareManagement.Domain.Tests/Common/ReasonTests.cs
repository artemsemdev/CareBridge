using CareManagement.Domain.Common;
using CareManagement.Domain.Tests.Support;

namespace CareManagement.Domain.Tests.Common;

public sealed class ReasonTests
{
    [Fact]
    public void Create_Text_ReturnsTrimmedReason()
    {
        var reason = Reason.Create("  Patient is travelling.  ").ShouldSucceed();

        reason.Value.ShouldBe("Patient is travelling.");
        reason.ToString().ShouldBe("Patient is travelling.");
    }

    [Fact]
    public void Create_MaxLength_ReturnsReason()
    {
        Reason.Create(new string('x', Reason.MaxLength)).ShouldSucceed();
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("   ")]
    public void Create_Blank_ReturnsValidationFailed(string? input)
    {
        Reason.Create(input).ShouldFailWith<DomainError.ValidationFailed>().Field.ShouldBe("reason");
    }

    [Fact]
    public void Create_TooLong_ReturnsValidationFailedForTheGivenField()
    {
        var error = Reason.Create(new string('x', Reason.MaxLength + 1), "skipReason").ShouldFailWith<DomainError.ValidationFailed>();

        error.Field.ShouldBe("skipReason");
    }
}
