using System.Text;

namespace CareBridge.DeviceSimulator.Scenarios;

/// <summary>
/// Turns scenarios into readings, deterministically: the readings of a patient depend only on the seed, the sample
/// interval and the sample number, never on the clock, the order of the calls or how they are batched. Sample
/// <c>n</c> is taken <c>n × sampleInterval</c> of scenario time after the simulation started, at
/// <c>offset = (n × sampleInterval) mod cycle</c> into the scenario; every signal of the scenario is read at each sample,
/// unless the offset is in a gap. A value is the signal's trend at the offset plus noise from a counter-based generator
/// keyed by (seed, patient, LOINC code, sample), rounded to the device's decimals and kept in the plausible range.
/// </summary>
internal static class ScenarioGenerator
{
    /// <summary>Generates the readings of samples <paramref name="fromSample"/> (included) to <paramref name="toSample"/> (excluded).</summary>
    /// <param name="patient">The simulated patient.</param>
    /// <param name="seed">The seed of the noise.</param>
    /// <param name="sampleInterval">The scenario time between two samples of a patient.</param>
    /// <param name="fromSample">The first sample number, 0 at the start of the simulation.</param>
    /// <param name="toSample">The sample number after the last one.</param>
    /// <returns>The readings, by sample and then in the order of the scenario's signals.</returns>
    public static IEnumerable<GeneratedReading> Generate(SimulatedPatient patient, int seed, TimeSpan sampleInterval, long fromSample, long toSample)
    {
        ArgumentNullException.ThrowIfNull(patient);
        ArgumentOutOfRangeException.ThrowIfLessThanOrEqual(sampleInterval, TimeSpan.Zero);
        ArgumentOutOfRangeException.ThrowIfNegative(fromSample);

        return GenerateIterator(patient, seed, sampleInterval, fromSample, toSample);
    }

    /// <summary>Gets the noise of one reading: a value in [-amplitude, amplitude], triangular around 0.</summary>
    /// <param name="seed">The seed.</param>
    /// <param name="patientRef">The patient reference.</param>
    /// <param name="code">The LOINC code.</param>
    /// <param name="sample">The sample number.</param>
    /// <param name="amplitude">The largest deviation.</param>
    /// <returns>The noise.</returns>
    public static decimal Noise(int seed, string patientRef, string code, long sample, decimal amplitude)
    {
        var key = Mix(unchecked((ulong)seed) ^ Fnv1a(patientRef) ^ Mix(Fnv1a(code)) ^ Mix(unchecked((ulong)sample) + 0x9E3779B97F4A7C15UL));
        var first = Unit(Mix(key));
        var second = Unit(Mix(key + 0x9E3779B97F4A7C15UL));

        // The sum of two uniform values is triangular: small deviations are common, the extremes rare.
        return (decimal)(first + second - 1d) * amplitude;
    }

    private static IEnumerable<GeneratedReading> GenerateIterator(SimulatedPatient patient, int seed, TimeSpan sampleInterval, long fromSample, long toSample)
    {
        var scenario = patient.Scenario;
        for (var sample = fromSample; sample < toSample; sample++)
        {
            var elapsed = sampleInterval * sample;
            var offset = TimeSpan.FromTicks(elapsed.Ticks % scenario.Cycle.Ticks);
            if (scenario.IsMissed(offset))
            {
                continue;
            }

            foreach (var signal in scenario.Signals)
            {
                var value = signal.TrendAt(offset) + Noise(seed, patient.PatientRef, signal.Vital.Code, sample, signal.Noise);
                yield return new GeneratedReading(patient, signal.Vital, signal.Vital.Report(value), sample, elapsed, offset);
            }
        }
    }

    // SplitMix64's finalizer: a well-mixed 64-bit value for every input, the same on every platform and run.
    private static ulong Mix(ulong value)
    {
        value = (value ^ (value >> 30)) * 0xBF58476D1CE4E5B9UL;
        value = (value ^ (value >> 27)) * 0x94D049BB133111EBUL;
        return value ^ (value >> 31);
    }

    // FNV-1a over the UTF-8 bytes: a stable hash of a string. string.GetHashCode is randomized per process.
    private static ulong Fnv1a(string text)
    {
        var hash = 0xCBF29CE484222325UL;
        foreach (var b in Encoding.UTF8.GetBytes(text))
        {
            hash = (hash ^ b) * 0x100000001B3UL;
        }

        return hash;
    }

    // The top 53 bits as a double in [0, 1).
    private static double Unit(ulong value) => (value >> 11) * (1.0 / (1UL << 53));
}

/// <summary>One generated reading, in scenario time.</summary>
/// <param name="Patient">The patient.</param>
/// <param name="Vital">The kind of reading.</param>
/// <param name="Value">The value the device reports.</param>
/// <param name="Sample">The sample number.</param>
/// <param name="Elapsed">The scenario time since the simulation started: <c>sample × sampleInterval</c>.</param>
/// <param name="Offset">The time into the scenario's cycle.</param>
internal sealed record GeneratedReading(SimulatedPatient Patient, VitalSign Vital, decimal Value, long Sample, TimeSpan Elapsed, TimeSpan Offset);
