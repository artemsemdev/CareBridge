namespace CareBridge.DeviceSimulator.Scenarios;

/// <summary>
/// A kind of reading the simulated devices take: its LOINC code, the one UCUM unit monitoring records it in, how many
/// decimals a device reports, and the plausible range monitoring accepts (the observation catalog in
/// src/Contexts/Monitoring/README.md). The simulator talks to monitoring over HTTP only, so these are literals of the
/// API contract, not a reference to the context; <c>DeviceSimulator.Tests</c> checks every generated reading against the
/// same ranges.
/// </summary>
/// <param name="Code">The LOINC code.</param>
/// <param name="Display">The display name, for logs and the README.</param>
/// <param name="Unit">The UCUM unit, exactly as the API requires it.</param>
/// <param name="Decimals">The decimals a device reports, at most the API's two.</param>
/// <param name="Minimum">The lowest plausible value, included.</param>
/// <param name="Maximum">The highest plausible value, included.</param>
internal sealed record VitalSign(string Code, string Display, string Unit, int Decimals, decimal Minimum, decimal Maximum)
{
    /// <summary>Heart rate, from the cuff or the pulse oximeter.</summary>
    public static readonly VitalSign HeartRate = new("8867-4", "Heart rate", "/min", 0, 20, 300);

    /// <summary>Systolic blood pressure, from the cuff.</summary>
    public static readonly VitalSign SystolicBloodPressure = new("8480-6", "Systolic blood pressure", "mm[Hg]", 0, 40, 300);

    /// <summary>Diastolic blood pressure, from the cuff.</summary>
    public static readonly VitalSign DiastolicBloodPressure = new("8462-4", "Diastolic blood pressure", "mm[Hg]", 0, 20, 200);

    /// <summary>Oxygen saturation, from the fingertip pulse oximeter.</summary>
    public static readonly VitalSign OxygenSaturation = new("59408-5", "Oxygen saturation by pulse oximetry", "%", 0, 50, 100);

    /// <summary>Body weight, from the home scale.</summary>
    public static readonly VitalSign BodyWeight = new("29463-7", "Body weight", "kg", 1, 20, 350);

    /// <summary>Blood glucose, from the glucose meter.</summary>
    public static readonly VitalSign BloodGlucose = new("2339-0", "Glucose in blood", "mg/dL", 0, 20, 600);

    /// <summary>Body temperature, from the thermometer.</summary>
    public static readonly VitalSign BodyTemperature = new("8310-5", "Body temperature", "Cel", 1, 30, 45);

    /// <summary>Gets every kind of reading.</summary>
    public static IReadOnlyList<VitalSign> All { get; } =
        [HeartRate, SystolicBloodPressure, DiastolicBloodPressure, OxygenSaturation, BodyWeight, BloodGlucose, BodyTemperature];

    /// <summary>Rounds a value to the device's decimals and keeps it inside the plausible range.</summary>
    /// <param name="value">The raw value.</param>
    /// <returns>The value a device reports.</returns>
    public decimal Report(decimal value) =>
        Math.Clamp(Math.Round(value, Decimals, MidpointRounding.AwayFromZero), Minimum, Maximum);
}
