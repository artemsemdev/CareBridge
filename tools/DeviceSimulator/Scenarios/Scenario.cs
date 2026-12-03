namespace CareBridge.DeviceSimulator.Scenarios;

/// <summary>
/// A scripted course of a patient's home readings, as data: the signals the devices measure, how each moves over the
/// scenario's <see cref="Cycle"/>, and the gaps in which no reading arrives. Times are scenario time from the start of a
/// cycle; the simulator plays the cycle again and again (<see cref="ScenarioGenerator"/>), so the demo never runs dry.
/// </summary>
/// <param name="Name">The scenario's name: <c>stable</c>, <c>deteriorating-heart-failure</c> or <c>missed-readings</c>.</param>
/// <param name="Cycle">The length of one run of the scenario, in scenario time.</param>
/// <param name="Signals">What the devices measure.</param>
/// <param name="Gaps">The windows of each cycle without any reading; none for a patient who never misses one.</param>
internal sealed record Scenario(string Name, TimeSpan Cycle, IReadOnlyList<Signal> Signals, IReadOnlyList<Gap> Gaps)
{
    /// <summary>The name of the scenario in which every value stays in range, with realistic noise.</summary>
    public const string Stable = "stable";

    /// <summary>The name of the scenario of decompensating heart failure: weight first, then heart rate and SpO2.</summary>
    public const string DeterioratingHeartFailure = "deteriorating-heart-failure";

    /// <summary>The name of the scenario of a patient who stops taking readings for a while.</summary>
    public const string MissedReadings = "missed-readings";

    /// <summary>Returns whether the readings at <paramref name="offset"/> into a cycle are missed.</summary>
    /// <param name="offset">The time into the cycle.</param>
    /// <returns><see langword="true"/> inside one of the <see cref="Gaps"/>.</returns>
    public bool IsMissed(TimeSpan offset) => Gaps.Any(gap => gap.Contains(offset));
}

/// <summary>
/// One measured signal: a baseline, symmetric device and day-to-day noise around it, and ramps that move it. A ramp adds
/// its change linearly between its start and end and keeps it afterwards, so ramps stack into a trend.
/// </summary>
/// <param name="Vital">The kind of reading.</param>
/// <param name="Baseline">The value at the start of a cycle, before noise.</param>
/// <param name="Noise">The largest deviation the noise adds or takes away.</param>
/// <param name="Ramps">The trends, in scenario time.</param>
internal sealed record Signal(VitalSign Vital, decimal Baseline, decimal Noise, IReadOnlyList<Ramp> Ramps)
{
    /// <summary>Creates a signal without a trend.</summary>
    /// <param name="vital">The kind of reading.</param>
    /// <param name="baseline">The value before noise.</param>
    /// <param name="noise">The largest deviation the noise adds or takes away.</param>
    /// <returns>The signal.</returns>
    public static Signal Steady(VitalSign vital, decimal baseline, decimal noise) => new(vital, baseline, noise, []);

    /// <summary>Gets the value before noise at <paramref name="offset"/> into a cycle: the baseline plus every ramp so far.</summary>
    /// <param name="offset">The time into the cycle.</param>
    /// <returns>The trend value.</returns>
    public decimal TrendAt(TimeSpan offset) => Baseline + Ramps.Sum(ramp => ramp.ChangeAt(offset));
}

/// <summary>A linear change of a signal between two points of a cycle, held after the end.</summary>
/// <param name="From">When the change starts.</param>
/// <param name="To">When the change is complete.</param>
/// <param name="Change">The total change, for example +2.6 kg.</param>
internal sealed record Ramp(TimeSpan From, TimeSpan To, decimal Change)
{
    /// <summary>Gets the part of the change reached at <paramref name="offset"/>.</summary>
    /// <param name="offset">The time into the cycle.</param>
    /// <returns>0 before <see cref="From"/>, <see cref="Change"/> from <see cref="To"/> on, linear in between.</returns>
    public decimal ChangeAt(TimeSpan offset) =>
        offset <= From ? 0m
        : offset >= To ? Change
        : Change * (decimal)((offset - From) / (To - From));
}

/// <summary>A window of a cycle in which the patient takes no reading.</summary>
/// <param name="From">The start, included.</param>
/// <param name="To">The end, excluded.</param>
internal sealed record Gap(TimeSpan From, TimeSpan To)
{
    /// <summary>Returns whether <paramref name="offset"/> is inside the gap.</summary>
    /// <param name="offset">The time into the cycle.</param>
    /// <returns><see langword="true"/> from <see cref="From"/> up to, not including, <see cref="To"/>.</returns>
    public bool Contains(TimeSpan offset) => offset >= From && offset < To;
}

/// <summary>A synthetic demo patient whose devices the simulator plays.</summary>
/// <param name="PatientRef">The synthetic patient reference of the demo caseload, for example <c>PT-900001</c>.</param>
/// <param name="CaseId">The fixed demo case id the readings are recorded for (docs/developer/demo-data.md).</param>
/// <param name="Condition">The primary condition, for logs and the README.</param>
/// <param name="Scenario">The scenario the patient follows.</param>
internal sealed record SimulatedPatient(string PatientRef, Guid CaseId, string Condition, Scenario Scenario);
