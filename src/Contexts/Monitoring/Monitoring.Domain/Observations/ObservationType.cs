using System.Collections.Frozen;
using Monitoring.Domain.Common;

namespace Monitoring.Domain.Observations;

/// <summary>
/// What an observation measures: a LOINC code, the one UCUM unit the context records it in, and the range of values a
/// living patient at home can plausibly produce. The catalog is closed: <see cref="All"/> lists every type the context
/// accepts, and a type is found by its code with <see cref="FromCode"/>.
/// </summary>
/// <remarks>
/// <para>
/// The plausible range is a data-quality bound, not a clinical threshold. A value outside it is a device artefact or a
/// typing error (a weight of 7.5 kg typed for 75 kg, a heart rate of 0 from a loose sensor), so it is refused at
/// ingestion. Whether a plausible value is abnormal is the rules engine's question (#70), with its own configurable
/// thresholds inside these ranges. The ranges keep the legacy Observation Service's bounds where it had one (heart rate,
/// systolic pressure, glucose, temperature, weight); SpO2 and diastolic pressure are new.
/// </para>
/// <para>
/// Units are UCUM codes, compared exactly: UCUM is case-sensitive, and <c>mm[Hg]</c>, <c>/min</c> and <c>Cel</c> are
/// the codes FHIR's vital-signs profiles require. Display units such as <c>mmHg</c>, <c>bpm</c> or <c>°C</c>, which the
/// legacy service accepted, are refused with a message that names the code to send. Glucose stays in mg/dL, as in the
/// legacy service and the rule catalog (<c>tests/AcceptanceCases/caregap/threshold-evaluator.json</c>); a feed in
/// mmol/L converts before it sends.
/// </para>
/// </remarks>
public sealed record ObservationType
{
    private ObservationType(string code, string display, string unit, decimal minimum, decimal maximum)
    {
        Code = code;
        Display = display;
        Unit = unit;
        Minimum = minimum;
        Maximum = maximum;
    }

    /// <summary>Heart rate (LOINC 8867-4), in beats per minute (UCUM <c>/min</c>).</summary>
    public static ObservationType HeartRate { get; } = new("8867-4", "Heart rate", "/min", 20m, 300m);

    /// <summary>Systolic blood pressure (LOINC 8480-6), in millimetres of mercury (UCUM <c>mm[Hg]</c>).</summary>
    public static ObservationType SystolicBloodPressure { get; } = new("8480-6", "Systolic blood pressure", "mm[Hg]", 40m, 300m);

    /// <summary>Diastolic blood pressure (LOINC 8462-4), in millimetres of mercury (UCUM <c>mm[Hg]</c>).</summary>
    public static ObservationType DiastolicBloodPressure { get; } = new("8462-4", "Diastolic blood pressure", "mm[Hg]", 20m, 200m);

    /// <summary>
    /// Oxygen saturation by pulse oximetry (LOINC 59408-5), in percent (UCUM <c>%</c>).
    /// </summary>
    /// <remarks>
    /// 59408-5 rather than the broader 2708-6 (oxygen saturation in arterial blood): every reading this context receives
    /// comes from a fingertip pulse oximeter at home or on the ward, never from an arterial blood gas, and 59408-5 says
    /// so. FHIR's pulse-oximetry profile codes it the same way and adds 2708-6 as a second coding, which an export can
    /// do without changing what is stored. Below 50 % a pulse oximeter is no longer measuring a living patient at home.
    /// </remarks>
    public static ObservationType OxygenSaturation { get; } = new("59408-5", "Oxygen saturation in Arterial blood by Pulse oximetry", "%", 50m, 100m);

    /// <summary>Body weight (LOINC 29463-7), in kilograms (UCUM <c>kg</c>).</summary>
    public static ObservationType BodyWeight { get; } = new("29463-7", "Body weight", "kg", 20m, 350m);

    /// <summary>
    /// Blood glucose (LOINC 2339-0, glucose mass per volume in blood), in milligrams per decilitre (UCUM <c>mg/dL</c>):
    /// the measuring range of home glucose meters.
    /// </summary>
    public static ObservationType BloodGlucose { get; } = new("2339-0", "Glucose [Mass/volume] in Blood", "mg/dL", 20m, 600m);

    /// <summary>Body temperature (LOINC 8310-5), in degrees Celsius (UCUM <c>Cel</c>).</summary>
    public static ObservationType BodyTemperature { get; } = new("8310-5", "Body temperature", "Cel", 30m, 45m);

    /// <summary>Gets every observation type the context accepts, in the order the API documents them.</summary>
    public static IReadOnlyList<ObservationType> All { get; } =
    [
        HeartRate,
        SystolicBloodPressure,
        DiastolicBloodPressure,
        OxygenSaturation,
        BodyWeight,
        BloodGlucose,
        BodyTemperature,
    ];

    private static readonly FrozenDictionary<string, ObservationType> ByCode = All.ToFrozenDictionary(type => type.Code, StringComparer.Ordinal);

    /// <summary>Gets the LOINC code, for example <c>8867-4</c>.</summary>
    public string Code { get; }

    /// <summary>Gets the LOINC display name, for example <c>Heart rate</c>.</summary>
    public string Display { get; }

    /// <summary>Gets the UCUM code of the unit the context records the type in, for example <c>/min</c>.</summary>
    public string Unit { get; }

    /// <summary>Gets the lowest plausible value, inclusive, in <see cref="Unit"/>.</summary>
    public decimal Minimum { get; }

    /// <summary>Gets the highest plausible value, inclusive, in <see cref="Unit"/>.</summary>
    public decimal Maximum { get; }

    /// <summary>Finds an observation type by its LOINC code.</summary>
    /// <param name="code">The code. Leading and trailing white space is removed; the match is exact.</param>
    /// <returns>The type, or <see cref="DomainError.ValidationFailed"/> on <c>code</c> when the catalog has none.</returns>
    public static Result<ObservationType> FromCode(string? code)
    {
        var trimmed = code?.Trim();
        if (string.IsNullOrEmpty(trimmed))
        {
            return new DomainError.ValidationFailed("code", "An observation code is required.");
        }

        return ByCode.TryGetValue(trimmed, out var type)
            ? type
            : new DomainError.ValidationFailed(
                "code",
                $"The observation code is not one the context records. Use a LOINC code: {string.Join(", ", All.Select(known => known.Code))}.");
    }

    /// <summary>Gets a value indicating whether a value lies in the plausible range.</summary>
    /// <param name="value">The value, in <see cref="Unit"/>.</param>
    /// <returns><see langword="true"/> when <see cref="Minimum"/> ≤ value ≤ <see cref="Maximum"/>.</returns>
    public bool IsPlausible(decimal value) => value >= Minimum && value <= Maximum;

    /// <inheritdoc/>
    public override string ToString() => Code;
}
