using Microsoft.Extensions.Options;

namespace CareBridge.DeviceSimulator.Simulation;

/// <summary>
/// How the simulator plays its scenarios, section <see cref="SectionName"/> (appsettings.json, environment variables such
/// as <c>DeviceSimulator__SpeedFactor</c>, command-line arguments). See README.md, "Rate".
/// </summary>
internal sealed class DeviceSimulatorOptions
{
    /// <summary>The configuration section: <c>DeviceSimulator</c>.</summary>
    public const string SectionName = "DeviceSimulator";

    /// <summary>The most readings the monitoring batch API takes in one request.</summary>
    public const int BatchLimit = 500;

    /// <summary>
    /// Gets or sets the base address of the monitoring API. The default, <c>https+http://monitoring</c>, resolves the
    /// AppHost resource <c>monitoring</c> through Aspire service discovery (HTTPS first, else HTTP): the simulator calls
    /// the context directly with its own token, not through the BFF, which serves browser sessions only (ADR-018).
    /// </summary>
    public Uri MonitoringBaseAddress { get; set; } = new("https+http://monitoring");

    /// <summary>Gets or sets the seed of the readings' noise. The same seed gives the same readings.</summary>
    public int Seed { get; set; } = 73;

    /// <summary>
    /// Gets or sets the scenario time between two readings of the same signal of a patient: each patient sends one
    /// reading per signal per interval (two to five readings), unless the scenario is in a gap.
    /// </summary>
    public TimeSpan SampleInterval { get; set; } = TimeSpan.FromHours(2);

    /// <summary>
    /// Gets or sets how much faster than real time the scenarios run: 1 is real time; the default, 2880, plays the 72-hour
    /// cycle of every scenario in 90 seconds, so the heart-failure trend crosses 2 kg about a minute after the start.
    /// </summary>
    public double SpeedFactor { get; set; } = 2880;

    /// <summary>Gets or sets the real time between two sends: the readings that fell due meanwhile go in one batch.</summary>
    public TimeSpan BatchInterval { get; set; } = TimeSpan.FromSeconds(5);

    /// <summary>Gets or sets the most readings per batch request, at most <see cref="BatchLimit"/>.</summary>
    public int MaxBatchSize { get; set; } = BatchLimit;

    /// <summary>
    /// Gets or sets the most readings kept while monitoring cannot take them. Beyond it the oldest are dropped (and
    /// logged), so a long outage does not grow the simulator's memory without bound.
    /// </summary>
    public int MaxPendingReadings { get; set; } = 10_000;
}

/// <summary>Refuses settings with which the simulator could not run, at start-up (<c>ValidateOnStart</c>).</summary>
internal sealed class DeviceSimulatorOptionsValidator : IValidateOptions<DeviceSimulatorOptions>
{
    public ValidateOptionsResult Validate(string? name, DeviceSimulatorOptions options)
    {
        ArgumentNullException.ThrowIfNull(options);

        const string section = DeviceSimulatorOptions.SectionName;
        var failures = new List<string>();
        if (options.MonitoringBaseAddress is not { IsAbsoluteUri: true })
        {
            failures.Add($"{section}:MonitoringBaseAddress must be an absolute URL, for example https+http://monitoring.");
        }

        if (options.SampleInterval <= TimeSpan.Zero)
        {
            failures.Add($"{section}:SampleInterval must be positive, for example 01:00:00.");
        }

        if (!double.IsFinite(options.SpeedFactor) || options.SpeedFactor < 1)
        {
            failures.Add($"{section}:SpeedFactor must be at least 1 (real time).");
        }

        if (options.BatchInterval < TimeSpan.FromMilliseconds(100))
        {
            failures.Add($"{section}:BatchInterval must be at least 00:00:00.1.");
        }

        if (options.MaxBatchSize is < 1 or > DeviceSimulatorOptions.BatchLimit)
        {
            failures.Add($"{section}:MaxBatchSize must be between 1 and {DeviceSimulatorOptions.BatchLimit}, the batch API's limit.");
        }

        if (options.MaxPendingReadings < options.MaxBatchSize)
        {
            failures.Add($"{section}:MaxPendingReadings must be at least MaxBatchSize.");
        }

        return failures.Count == 0 ? ValidateOptionsResult.Success : ValidateOptionsResult.Fail(failures);
    }
}
