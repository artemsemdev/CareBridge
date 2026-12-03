using Monitoring.Domain.Observations;
using Monitoring.Domain.Tests.Support;

namespace Monitoring.Domain.Tests.Observations;

/// <summary>A measurement: the type's UCUM unit, a value in the plausible range, at most two decimal places.</summary>
public sealed class MeasurementTests
{
    [Theory]
    [InlineData("8867-4", "72", "/min")]
    [InlineData("8480-6", "128", "mm[Hg]")]
    [InlineData("8462-4", "82", "mm[Hg]")]
    [InlineData("59408-5", "96", "%")]
    [InlineData("29463-7", "81.4", "kg")]
    [InlineData("2339-0", "142", "mg/dL")]
    [InlineData("8310-5", "37.25", "Cel")]
    public void Create_PlausibleValueInTheTypesUnit_ReturnsTheMeasurement(string code, string value, string unit)
    {
        var type = ObservationType.FromCode(code).ShouldSucceed();
        var parsed = decimal.Parse(value, System.Globalization.CultureInfo.InvariantCulture);

        var measurement = Measurement.Create(type, parsed, unit).ShouldSucceed();

        (measurement.Type, measurement.Value, measurement.Unit).ShouldBe((type, parsed, unit));
        measurement.ToString().ShouldBe($"{value} {unit}");
    }

    [Fact]
    public void Create_TrimsTheUnit() =>
        Measurement.Create(ObservationType.BodyWeight, 80m, " kg ").ShouldSucceed().Unit.ShouldBe("kg");

    [Theory]
    [InlineData("8867-4", "bpm")] // the legacy service's display units
    [InlineData("8480-6", "mmHg")]
    [InlineData("8310-5", "°C")]
    [InlineData("8310-5", "C")]
    [InlineData("8480-6", "MM[HG]")] // UCUM is case-sensitive
    [InlineData("29463-7", "KG")]
    [InlineData("29463-7", "[lb_av]")] // a real UCUM unit, but not the one the context records
    [InlineData("2339-0", "mmol/L")]
    [InlineData("8867-4", "%")]
    public void Create_AnotherUnit_ReturnsValidationFailedOnUnit_NamingTheUnitToSend(string code, string unit)
    {
        var type = ObservationType.FromCode(code).ShouldSucceed();

        var error = Measurement.Create(type, type.Minimum, unit).ShouldFailOn("unit");

        error.Problem.ShouldContain($"recorded in {type.Unit} (UCUM");
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("  ")]
    public void Create_NoUnit_ReturnsValidationFailedOnUnit(string? unit) =>
        Measurement.Create(ObservationType.HeartRate, 72m, unit).ShouldFailOn("unit").Problem.ShouldContain("A unit is required");

    [Theory]
    [InlineData("8867-4", "19.99")]
    [InlineData("8867-4", "300.01")]
    [InlineData("8867-4", "0")]
    [InlineData("8480-6", "39")]
    [InlineData("8462-4", "201")]
    [InlineData("59408-5", "49.9")]
    [InlineData("59408-5", "100.1")]
    [InlineData("29463-7", "7.5")]
    [InlineData("2339-0", "601")]
    [InlineData("8310-5", "98.6")]
    [InlineData("8310-5", "-1")]
    public void Create_ValueOutsideThePlausibleRange_ReturnsValidationFailedOnValue(string code, string value)
    {
        var type = ObservationType.FromCode(code).ShouldSucceed();

        var error = Measurement.Create(type, decimal.Parse(value, System.Globalization.CultureInfo.InvariantCulture), type.Unit).ShouldFailOn("value");

        error.Problem.ShouldBe($"The value is not a plausible {type.Display}: it must be from {type.Minimum} to {type.Maximum} {type.Unit}.");
    }

    [Theory]
    [InlineData("72.001")]
    [InlineData("72.125")]
    public void Create_MoreThanTwoDecimalPlaces_ReturnsValidationFailedOnValue(string value) =>
        Measurement.Create(ObservationType.HeartRate, decimal.Parse(value, System.Globalization.CultureInfo.InvariantCulture), "/min")
            .ShouldFailOn("value").Problem.ShouldBe("A value has at most 2 decimal places.");

    [Fact]
    public void Create_TrailingZerosBeyondTwoPlaces_AreNotExtraPrecision() =>
        Measurement.Create(ObservationType.HeartRate, 72.000m, "/min").ShouldSucceed().Value.ShouldBe(72m);

    [Fact]
    public void Create_WrongUnitAndImplausibleValue_ReportsTheUnit_BecauseARangeOnlyHoldsInItsOwnUnit() =>
        Measurement.Create(ObservationType.BodyTemperature, 98.6m, "[degF]").ShouldFailOn("unit");

    [Fact]
    public void Create_SameValueAndType_AreEqual() =>
        Measurement.Create(ObservationType.HeartRate, 72m, "/min").ShouldSucceed()
            .ShouldBe(Measurement.Create(ObservationType.HeartRate, 72.0m, "/min").ShouldSucceed());
}
