using CareManagement.Domain.CarePlans;
using CareManagement.Domain.Common;
using CareManagement.Domain.Tests.Support;

namespace CareManagement.Domain.Tests.CarePlans;

public sealed class TemplateRefTests
{
    [Theory]
    [InlineData("general", 1)]
    [InlineData(" heart-failure ", 3)]
    [InlineData("post-surgical-2", 12)]
    public void Create_Valid_ReturnsTrimmedReference(string code, int version)
    {
        var template = TemplateRef.Create(code, version).ShouldSucceed();

        template.Code.ShouldBe(code.Trim());
        template.Version.ShouldBe(version);
        template.ToString().ShouldBe($"{code.Trim()}@{version}");
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("Heart-Failure")]
    [InlineData("heart failure")]
    [InlineData("heart--failure")]
    [InlineData("-heart")]
    [InlineData("heart-")]
    [InlineData("1-general")]
    [InlineData("heart_failure")]
    public void Create_MalformedCode_ReturnsValidationFailed(string? code)
    {
        TemplateRef.Create(code, 1).ShouldFailWith<DomainError.ValidationFailed>().Field.ShouldBe("templateCode");
    }

    [Fact]
    public void Create_TooLongCode_ReturnsValidationFailed()
    {
        TemplateRef.Create(new string('a', 65), 1).ShouldFailWith<DomainError.ValidationFailed>().Field.ShouldBe("templateCode");
    }

    [Theory]
    [InlineData(0)]
    [InlineData(-1)]
    public void Create_VersionBelowOne_ReturnsValidationFailed(int version)
    {
        TemplateRef.Create("general", version).ShouldFailWith<DomainError.ValidationFailed>().Field.ShouldBe("templateVersion");
    }
}
