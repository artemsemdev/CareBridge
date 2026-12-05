namespace CareBridge.SyntheticData.Dataset;

/// <summary>
/// An observation type the generator records, with the code and unit monitoring's catalog expects and the limits its
/// rules alert at (src/Contexts/Monitoring, "Rules"). Literals, because the tool references no context; the tests check
/// them against monitoring's <c>ObservationType</c> catalog and <c>RuleCatalog</c>.
/// </summary>
/// <param name="Code">The LOINC code.</param>
/// <param name="Unit">The UCUM unit.</param>
/// <param name="Decimals">How many decimals a device sends: 0 or 1.</param>
/// <param name="AlertBelow">A reading strictly below it raises an alert; <see langword="null"/> when no rule looks down.</param>
/// <param name="AlertAbove">A reading strictly above it raises an alert; <see langword="null"/> when no threshold rule looks up.</param>
internal sealed record VitalSign(string Code, string Unit, int Decimals, decimal? AlertBelow, decimal? AlertAbove)
{
    /// <summary>Heart rate: <c>threshold.heart-rate</c> alerts below 50 and above 120 /min.</summary>
    public static readonly VitalSign HeartRate = new("8867-4", "/min", 0, 50m, 120m);

    /// <summary>Systolic blood pressure: <c>threshold.systolic-blood-pressure</c> alerts above 140 mm[Hg].</summary>
    public static readonly VitalSign SystolicBloodPressure = new("8480-6", "mm[Hg]", 0, null, 140m);

    /// <summary>Diastolic blood pressure: <c>threshold.diastolic-blood-pressure</c> alerts above 90 mm[Hg].</summary>
    public static readonly VitalSign DiastolicBloodPressure = new("8462-4", "mm[Hg]", 0, null, 90m);

    /// <summary>Oxygen saturation: <c>threshold.oxygen-saturation</c> alerts below 94 % (critical below 90).</summary>
    public static readonly VitalSign OxygenSaturation = new("59408-5", "%", 0, 94m, null);

    /// <summary>
    /// Body weight: no threshold; <c>trend.weight-gain</c> alerts on a rise of more than 2 kg within 48 hours or 2.5 kg
    /// within 7 days (<see cref="WeightGainWithin48Hours"/>).
    /// </summary>
    public static readonly VitalSign BodyWeight = new("29463-7", "kg", 1, null, null);

    /// <summary>Blood glucose: <c>threshold.blood-glucose</c> alerts below 70 and above 300 mg/dL.</summary>
    public static readonly VitalSign BloodGlucose = new("2339-0", "mg/dL", 0, 70m, 300m);

    /// <summary>Body temperature: <c>threshold.body-temperature</c> alerts above 38.5 Cel.</summary>
    public static readonly VitalSign BodyTemperature = new("8310-5", "Cel", 1, null, 38.5m);

    /// <summary>The rise of body weight within 48 hours that <c>trend.weight-gain</c> grades as high: more than this.</summary>
    public const decimal WeightGainWithin48Hours = 2m;

    /// <summary>The rise of body weight within 7 days that <c>trend.weight-gain</c> grades as medium: more than this.</summary>
    public const decimal WeightGainWithin7Days = 2.5m;

    /// <summary>Gets every type the generator records.</summary>
    public static IReadOnlyList<VitalSign> All { get; } =
        [HeartRate, SystolicBloodPressure, DiastolicBloodPressure, OxygenSaturation, BodyWeight, BloodGlucose, BodyTemperature];

    /// <summary>Returns whether a single reading of this type raises a threshold alert.</summary>
    /// <param name="value">The value.</param>
    /// <returns><see langword="true"/> outside the alert limits.</returns>
    public bool Alerts(decimal value) => value < AlertBelow || value > AlertAbove;

    /// <summary>Rounds a value to the decimals a device sends.</summary>
    /// <param name="value">The value.</param>
    /// <returns>The rounded value.</returns>
    public decimal Round(decimal value) => Math.Round(value, Decimals, MidpointRounding.AwayFromZero);
}
