using Monitoring.Domain.Observations;
using Monitoring.Domain.Tests.Support;

namespace Monitoring.Domain.Tests.Observations;

/// <summary>
/// The observation type catalog: the LOINC codes, UCUM units and plausible ranges, written out here independently of the
/// code, so a change to the catalog is a deliberate change to this table too.
/// </summary>
public sealed class ObservationTypeTests
{
    public static TheoryData<string, string, string, decimal, decimal> Catalog => new()
    {
        // LOINC code, display, UCUM unit, plausible minimum and maximum (inclusive)
        { "8867-4", "Heart rate", "/min", 20m, 300m },
        { "8480-6", "Systolic blood pressure", "mm[Hg]", 40m, 300m },
        { "8462-4", "Diastolic blood pressure", "mm[Hg]", 20m, 200m },
        { "59408-5", "Oxygen saturation in Arterial blood by Pulse oximetry", "%", 50m, 100m },
        { "29463-7", "Body weight", "kg", 20m, 350m },
        { "2339-0", "Glucose [Mass/volume] in Blood", "mg/dL", 20m, 600m },
        { "8310-5", "Body temperature", "Cel", 30m, 45m },
    };

    [Theory]
    [MemberData(nameof(Catalog))]
    public void FromCode_KnownLoincCode_ReturnsTheTypeWithItsUnitAndRange(string code, string display, string unit, decimal minimum, decimal maximum)
    {
        var type = ObservationType.FromCode(code).ShouldSucceed();

        (type.Code, type.Display, type.Unit, type.Minimum, type.Maximum).ShouldBe((code, display, unit, minimum, maximum));
        type.ToString().ShouldBe(code);
    }

    [Fact]
    public void All_IsExactlyTheCatalog_WithUniqueCodes()
    {
        ObservationType.All.Select(type => type.Code).ShouldBe(Catalog.Select(row => (string)row.Data.Item1));
        ObservationType.All.Select(type => type.Code).ShouldBeUnique();
    }

    [Fact]
    public void FromCode_TrimsTheCode() =>
        ObservationType.FromCode(" 8867-4 ").ShouldSucceed().ShouldBeSameAs(ObservationType.HeartRate);

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("   ")]
    public void FromCode_Missing_ReturnsValidationFailedOnCode(string? code) =>
        ObservationType.FromCode(code).ShouldFailOn("code").Problem.ShouldBe("An observation code is required.");

    [Theory]
    [InlineData("2708-6")] // oxygen saturation in arterial blood: the context records pulse oximetry, 59408-5
    [InlineData("85354-9")] // a blood pressure panel: systolic and diastolic are separate observations
    [InlineData("HeartRate")] // the legacy enum name
    [InlineData("8867")]
    public void FromCode_NotInTheCatalog_ReturnsValidationFailedListingTheCodes(string code)
    {
        var error = ObservationType.FromCode(code).ShouldFailOn("code");

        error.Problem.ShouldContain("8867-4, 8480-6, 8462-4, 59408-5, 29463-7, 2339-0, 8310-5");
    }

    [Theory]
    [MemberData(nameof(Catalog))]
    public void IsPlausible_IncludesBothBounds_AndNothingOutside(string code, string display, string unit, decimal minimum, decimal maximum)
    {
        _ = (display, unit);
        var type = ObservationType.FromCode(code).ShouldSucceed();

        type.IsPlausible(minimum).ShouldBeTrue();
        type.IsPlausible(maximum).ShouldBeTrue();
        type.IsPlausible(minimum - 0.01m).ShouldBeFalse();
        type.IsPlausible(maximum + 0.01m).ShouldBeFalse();
    }
}
