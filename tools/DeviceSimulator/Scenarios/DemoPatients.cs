namespace CareBridge.DeviceSimulator.Scenarios;

/// <summary>
/// The synthetic demo patients the simulator plays (ADR-010: synthetic data only), one scenario each. The patient
/// references and case ids are the demo caseload's fixed ones, which care-management's and monitoring's seeders use too;
/// docs/developer/demo-data.md lists them. They are literals here because the simulator references no context.
/// </summary>
/// <remarks>
/// Every value stays inside the plausible range of its type. The stable patients also stay inside the legacy alert
/// thresholds (tests/AcceptanceCases/caregap/threshold-evaluator.json: systolic at most 140 mm[Hg], heart rate 50 to 120
/// /min, SpO2 at least 94 %, glucose 70 to 300 mg/dL, temperature at most 38.5 Cel), so only the scenarios meant to raise
/// alerts do.
/// </remarks>
internal static class DemoPatients
{
    /// <summary>The length of every scenario's cycle: three days of scenario time.</summary>
    public static readonly TimeSpan Cycle = TimeSpan.FromHours(72);

    /// <summary>
    /// <c>PT-900001</c>, heart failure (I50.9), deteriorating: flat for six hours, then the weight climbs 2.6 kg over the
    /// next 48 hours (above the 2 kg in 48 hours of the trend rule, #70, even with the scale's noise), and from hour 42 the
    /// heart rate rises by 30 /min and the SpO2 falls by 7 points, below 94 % and then below 90 %. The cycle then starts
    /// again from the baseline, as after a diuretic adjustment.
    /// </summary>
    public static readonly SimulatedPatient HeartFailure = new(
        "PT-900001",
        CaseIdOf("PT-900001"),
        "Heart failure (I50.9)",
        new Scenario(
            Scenario.DeterioratingHeartFailure,
            Cycle,
            [
                new Signal(VitalSign.BodyWeight, 84.8m, 0.15m, [new Ramp(TimeSpan.FromHours(6), TimeSpan.FromHours(54), 2.6m)]),
                new Signal(VitalSign.HeartRate, 76m, 3m, [new Ramp(TimeSpan.FromHours(42), TimeSpan.FromHours(66), 30m)]),
                new Signal(VitalSign.OxygenSaturation, 96m, 1m, [new Ramp(TimeSpan.FromHours(42), TimeSpan.FromHours(66), -7m)]),
                Signal.Steady(VitalSign.SystolicBloodPressure, 128m, 4m),
                Signal.Steady(VitalSign.DiastolicBloodPressure, 80m, 3m),
            ],
            []));

    /// <summary><c>PT-900002</c>, COPD (J44.1), stable: SpO2 and heart rate from the pulse oximeter.</summary>
    public static readonly SimulatedPatient Copd = new(
        "PT-900002",
        CaseIdOf("PT-900002"),
        "COPD (J44.1)",
        new Scenario(
            Scenario.Stable,
            Cycle,
            [
                Signal.Steady(VitalSign.OxygenSaturation, 96m, 1.4m),
                Signal.Steady(VitalSign.HeartRate, 84m, 4m),
            ],
            []));

    /// <summary><c>PT-900003</c>, after surgery (Z48.812), stable: temperature, heart rate and blood pressure.</summary>
    public static readonly SimulatedPatient PostSurgical = new(
        "PT-900003",
        CaseIdOf("PT-900003"),
        "Aftercare following surgery (Z48.812)",
        new Scenario(
            Scenario.Stable,
            Cycle,
            [
                Signal.Steady(VitalSign.BodyTemperature, 36.8m, 0.3m),
                Signal.Steady(VitalSign.HeartRate, 78m, 4m),
                Signal.Steady(VitalSign.SystolicBloodPressure, 122m, 6m),
                Signal.Steady(VitalSign.DiastolicBloodPressure, 76m, 4m),
            ],
            []));

    /// <summary>
    /// <c>PT-900004</c>, type 2 diabetes (E11.65), missed readings: glucose and weight in range, but nothing arrives for a
    /// whole day (hours 18 to 42) and again for six hours (54 to 60) of every cycle.
    /// </summary>
    public static readonly SimulatedPatient Diabetes = new(
        "PT-900004",
        CaseIdOf("PT-900004"),
        "Type 2 diabetes (E11.65)",
        new Scenario(
            Scenario.MissedReadings,
            Cycle,
            [
                Signal.Steady(VitalSign.BloodGlucose, 150m, 25m),
                Signal.Steady(VitalSign.BodyWeight, 96m, 0.2m),
            ],
            [
                new Gap(TimeSpan.FromHours(18), TimeSpan.FromHours(42)),
                new Gap(TimeSpan.FromHours(54), TimeSpan.FromHours(60)),
            ]));

    /// <summary>Gets every simulated patient, in patient reference order.</summary>
    public static IReadOnlyList<SimulatedPatient> All { get; } = [HeartFailure, Copd, PostSurgical, Diabetes];

    /// <summary>
    /// The fixed demo case id of a synthetic patient: <c>PT-900001</c> is <c>0190d000-0000-7000-8000-000000900001</c>
    /// (docs/developer/demo-data.md).
    /// </summary>
    /// <param name="patientRef">The synthetic patient reference, <c>PT-</c> and six digits.</param>
    /// <returns>The case id.</returns>
    public static Guid CaseIdOf(string patientRef)
    {
        ArgumentNullException.ThrowIfNull(patientRef);
        return Guid.Parse($"0190d000-0000-7000-8000-{patientRef["PT-".Length..].PadLeft(12, '0')}");
    }
}
