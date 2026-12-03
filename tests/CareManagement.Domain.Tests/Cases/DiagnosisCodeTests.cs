using CareManagement.Domain.Cases;
using CareManagement.Domain.Common;
using CareManagement.Domain.Tests.Support;

namespace CareManagement.Domain.Tests.Cases;

public sealed class DiagnosisCodeTests
{
    [Theory]
    [InlineData("I50.9", "I50.9", "I50")]
    [InlineData("i50.9", "I50.9", "I50")]
    [InlineData(" J44.1 ", "J44.1", "J44")]
    [InlineData("I509", "I50.9", "I50")]
    [InlineData("I50", "I50", "I50")]
    [InlineData("E11.65", "E11.65", "E11")]
    [InlineData("S72.001A", "S72.001A", "S72")]
    [InlineData("M1A.0710", "M1A.0710", "M1A")]
    [InlineData("C7B.00", "C7B.00", "C7B")]
    [InlineData("U07.1", "U07.1", "U07")]
    [InlineData("Z3A.39", "Z3A.39", "Z3A")]
    public void Create_IcdShaped_ReturnsNormalizedCode(string input, string expected, string category)
    {
        var code = DiagnosisCode.Create(input).ShouldSucceed();

        code.Value.ShouldBe(expected);
        code.Category.ShouldBe(category);
        code.ToString().ShouldBe(expected);
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("  ")]
    [InlineData("I5")]
    [InlineData("150.9")]
    [InlineData("IA0.9")]
    [InlineData("I5C.9")]
    [InlineData("I50.")]
    [InlineData("I50.12345")]
    [InlineData("I.509")]
    [InlineData("I50-9")]
    [InlineData("I50.9 heart failure")]
    [InlineData("Heart failure")]
    public void Create_Malformed_ReturnsValidationFailed(string? input)
    {
        var error = DiagnosisCode.Create(input).ShouldFailWith<DomainError.ValidationFailed>();

        error.Field.ShouldBe("diagnosisCode");
    }
}
