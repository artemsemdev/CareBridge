using CareManagement.Domain.Cases;
using CareManagement.Domain.Common;
using CareManagement.Domain.Tests.Support;

namespace CareManagement.Domain.Tests.Cases;

public sealed class PatientRefTests
{
    [Theory]
    [InlineData("PT-000101", "PT-000101")]
    [InlineData("PT-1234567890", "PT-1234567890")]
    [InlineData("  pt-000101 ", "PT-000101")]
    public void Create_WellFormed_ReturnsNormalizedReference(string input, string expected)
    {
        var patientRef = PatientRef.Create(input).ShouldSucceed();

        patientRef.Value.ShouldBe(expected);
        patientRef.ToString().ShouldBe(expected);
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("   ")]
    [InlineData("PT-12345")]
    [InlineData("PT-12345678901")]
    [InlineData("PT000101")]
    [InlineData("SYN-000101")]
    [InlineData("PT-00010A")]
    [InlineData("PT- 000101")]
    [InlineData("Jane Doe")]
    public void Create_Malformed_ReturnsValidationFailed(string? input)
    {
        var error = PatientRef.Create(input).ShouldFailWith<DomainError.ValidationFailed>();

        error.Field.ShouldBe("patientRef");
    }

    [Fact]
    public void Equality_IsByValue()
    {
        PatientRef.Create("pt-000101").ShouldSucceed().ShouldBe(PatientRef.Create("PT-000101").ShouldSucceed());
    }
}
