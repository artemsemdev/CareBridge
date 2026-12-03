using System.Globalization;
using Monitoring.Api.Features.Shared;
using Monitoring.Domain.Observations;

namespace Monitoring.Api.Tests.Features;

/// <summary>The representation of an observation, without Docker.</summary>
public sealed class ObservationResponseTests
{
    private static readonly DateTimeOffset Now = new(2026, 12, 3, 9, 30, 0, TimeSpan.Zero);

    [Theory]
    [InlineData("72.00", "72")]
    [InlineData("98.60", "98.6")]
    [InlineData("36.75", "36.75")]
    [InlineData("100", "100")]
    [InlineData("120.0", "120")]
    public void From_DropsTrailingZeros_AndKeepsTheValue(string stored, string returned)
    {
        var value = decimal.Parse(stored, CultureInfo.InvariantCulture);
        var type = value > 50m ? ObservationType.HeartRate : ObservationType.BodyTemperature;

        var response = ObservationResponse.From(Record(type, value));

        response.Value.ShouldBe(value);
        response.Value.ToString(CultureInfo.InvariantCulture).ShouldBe(returned);
    }

    [Fact]
    public void From_CopiesTheObservation()
    {
        var observation = Record(ObservationType.OxygenSaturation, 94m);

        var response = ObservationResponse.From(observation);

        response.ShouldBe(new ObservationResponse(
            observation.Id,
            observation.CaseId,
            "59408-5",
            ObservationType.OxygenSaturation.Display,
            94m,
            "%",
            observation.EffectiveAt,
            ObservationSource.Manual,
            Now));
    }

    private static Observation Record(ObservationType type, decimal value)
    {
        var measurement = Measurement.Create(type, value, type.Unit).Value.ShouldBeOfType<Measurement>();
        var effectiveAt = EffectiveTime.Create(Now.AddHours(-1), Now).Value.ShouldBeOfType<EffectiveTime>();
        return Observation.Record(Guid.CreateVersion7(), measurement, effectiveAt, ObservationSource.Manual, Now).Value.ShouldBeOfType<Observation>();
    }
}
