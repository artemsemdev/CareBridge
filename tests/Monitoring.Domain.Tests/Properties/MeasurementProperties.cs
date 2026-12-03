using CsCheck;
using Monitoring.Domain.Common;
using Monitoring.Domain.Observations;
using Monitoring.Domain.Tests.Support;

namespace Monitoring.Domain.Tests.Properties;

/// <summary>
/// Property-based tests (CsCheck, ADR-019 layer 2) of the unit and range checks: for every observation type and random
/// values and units, a measurement is accepted exactly when its unit is the type's UCUM unit, its value is inside the
/// plausible range and it has at most two decimal places, and an accepted value is kept exactly. A failure prints a seed;
/// add it as <c>seed:</c> to replay the case.
/// </summary>
public sealed class MeasurementProperties
{
    private const long Iterations = 2_000;

    private static readonly string[] UnitLikeStrings =
        ["/min", "mm[Hg]", "%", "kg", "mg/dL", "Cel", " kg ", "bpm", "mmHg", "°C", "MM[HG]", "Kg", "[lb_av]", "mmol/L", "[degF]", "/s", ""];

    private static readonly Gen<ObservationType> Types = Gen.Int[0, ObservationType.All.Count - 1].Select(index => ObservationType.All[index]);

    /// <summary>
    /// Values from -1,000 to 1,000 in hundredths, so around and across every range with both bounds included, and half of
    /// them with up to two more decimal places than the context keeps.
    /// </summary>
    private static readonly Gen<decimal> Values = Gen.Select(
        Gen.Int[-100_000, 100_000],
        Gen.Int[0, 99],
        Gen.Bool,
        (hundredths, tenThousandths, finer) => (hundredths / 100m) + (finer ? tenThousandths / 10_000m : 0m));

    /// <summary>Strings that look like units: the UCUM and display units of every type, case variants, and noise.</summary>
    private static readonly Gen<string> Units = Gen.Frequency(
        (3, Gen.Int[0, UnitLikeStrings.Length - 1].Select(index => UnitLikeStrings[index])),
        (1, Gen.String["abcdefghijklmnopqrstuvwxyzABCDEFGHIJKLMNOPQRSTUVWXYZ0123456789[]/%_ °"]));

    [Fact]
    public void InTheTypesUnit_AValueIsAcceptedExactlyWhenPlausibleWithAtMostTwoDecimalPlaces() =>
        Gen.Select(Types, Values).Sample((type, value) =>
        {
            var expected = value >= type.Minimum && value <= type.Maximum && decimal.Round(value, Measurement.MaxDecimalPlaces) == value;

            var result = Measurement.Create(type, value, type.Unit);

            if (expected)
            {
                var measurement = result.ShouldSucceed();
                measurement.Value.ShouldBe(value);
                measurement.Unit.ShouldBe(type.Unit);
                measurement.Type.ShouldBeSameAs(type);
            }
            else
            {
                result.ShouldFailOn("value");
            }
        }, iter: Iterations);

    [Fact]
    public void AnyOtherUnit_IsRefusedOnTheUnit_WhateverTheValue() =>
        Gen.Select(Types, Values, Units).Sample((type, value, unit) =>
        {
            var result = Measurement.Create(type, value, unit);

            if (string.Equals(unit.Trim(), type.Unit, StringComparison.Ordinal))
            {
                // The unit is never the problem; the value may be.
                (result.Error as DomainError.ValidationFailed)?.Field.ShouldBe("value");
            }
            else
            {
                result.ShouldFailOn("unit").Problem.ShouldContain(type.Unit);
            }
        }, iter: Iterations);

    [Fact]
    public void EveryPlausibleValueInHundredths_IsAccepted() =>
        Types.SelectMany(type => Gen.Int[(int)(type.Minimum * 100), (int)(type.Maximum * 100)].Select(hundredths => (type, value: hundredths / 100m)))
            .Sample(sample => Measurement.Create(sample.type, sample.value, sample.type.Unit).ShouldSucceed().Value.ShouldBe(sample.value), iter: Iterations);
}
