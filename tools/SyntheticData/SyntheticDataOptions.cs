using CareBridge.SyntheticData.Dataset;
using Microsoft.Extensions.Options;

namespace CareBridge.SyntheticData;

/// <summary>
/// The generator's settings, section <see cref="SectionName"/> (appsettings.json; the AppHost sets the API scopes, the
/// seed and the coordinator).
/// </summary>
internal sealed class SyntheticDataOptions
{
    /// <summary>The configuration section: <c>SyntheticData</c>.</summary>
    public const string SectionName = "SyntheticData";

    /// <summary>Gets or sets the seed. The same seed and day always give the same dataset. Default <see cref="DemoDatasetGenerator.DefaultSeed"/>.</summary>
    public int Seed { get; set; } = DemoDatasetGenerator.DefaultSeed;

    /// <summary>
    /// Gets or sets how many patients to generate besides the eight with fixed ids. Default
    /// <see cref="DemoDatasetGenerator.DefaultGeneratedPatients"/>, about 60 cases in all.
    /// </summary>
    public int GeneratedPatients { get; set; } = DemoDatasetGenerator.DefaultGeneratedPatients;

    /// <summary>
    /// Gets or sets a value indicating whether to empty the context databases' demo data first. Default
    /// <see langword="true"/>: the fixed case ids must be free for the generator to open its cases with them.
    /// </summary>
    public bool Reset { get; set; } = true;

    /// <summary>
    /// Gets or sets the subject of the coordinator who gets the assigned tasks, for example the local realm's
    /// <c>synthetic-persona-cora</c>. Without one, the tasks the dataset assigns stay unassigned.
    /// </summary>
    public string? CoordinatorSubject { get; set; }

    /// <summary>Gets or sets the care management API.</summary>
    public ContextApiOptions CareManagement { get; set; } = new() { BaseAddress = new Uri("https+http://care-management"), Scope = "carebridge-care-management" };

    /// <summary>Gets or sets the monitoring API.</summary>
    public ContextApiOptions Monitoring { get; set; } = new() { BaseAddress = new Uri("https+http://monitoring"), Scope = "carebridge-monitoring" };

    /// <summary>Gets or sets the coordination API.</summary>
    public ContextApiOptions Coordination { get; set; } = new() { BaseAddress = new Uri("https+http://coordination"), Scope = "carebridge-coordination" };

    /// <summary>Gets or sets how many requests run at once. Default 8.</summary>
    public int MaxParallelism { get; set; } = 8;

    /// <summary>
    /// Gets or sets how long to wait for the alerts the readings raise and the tasks coordination creates from them. Default
    /// five minutes: the tasks travel over the Service Bus, and the local emulator throttles the burst of events a run
    /// publishes (#287), which once held them for more than two minutes.
    /// </summary>
    public TimeSpan SettleTimeout { get; set; } = TimeSpan.FromMinutes(5);
}

/// <summary>A context API the generator calls.</summary>
internal sealed class ContextApiOptions
{
    /// <summary>Gets or sets the base address; an Aspire service discovery name such as <c>https+http://monitoring</c>.</summary>
    public Uri? BaseAddress { get; set; }

    /// <summary>
    /// Gets or sets the scope of the API's tokens: the client scope of its audience in the local realm
    /// (<c>carebridge-monitoring</c>), <c>api://{tenant ID}/carebridge-monitoring/.default</c> in Entra External ID.
    /// </summary>
    public string? Scope { get; set; }
}

/// <summary>Refuses settings the generator cannot run with, at start-up.</summary>
internal sealed class SyntheticDataOptionsValidator : IValidateOptions<SyntheticDataOptions>
{
    public ValidateOptionsResult Validate(string? name, SyntheticDataOptions options)
    {
        ArgumentNullException.ThrowIfNull(options);

        const string section = SyntheticDataOptions.SectionName;
        var failures = new List<string>();
        if (options.GeneratedPatients is < 0 or > DemoDatasetGenerator.MaxGeneratedPatients)
        {
            failures.Add($"{section}:GeneratedPatients must be 0 to {DemoDatasetGenerator.MaxGeneratedPatients}.");
        }

        if (options.MaxParallelism is < 1 or > 32)
        {
            failures.Add($"{section}:MaxParallelism must be 1 to 32.");
        }

        if (options.SettleTimeout <= TimeSpan.Zero)
        {
            failures.Add($"{section}:SettleTimeout must be positive.");
        }

        foreach (var (api, settings) in new[] { ("CareManagement", options.CareManagement), ("Monitoring", options.Monitoring), ("Coordination", options.Coordination) })
        {
            if (settings.BaseAddress is not { IsAbsoluteUri: true })
            {
                failures.Add($"{section}:{api}:BaseAddress must be an absolute URL or an Aspire service name such as https+http://monitoring.");
            }

            if (settings.Scope is null)
            {
                failures.Add($"{section}:{api}:Scope is not configured: the API's audience scope.");
            }
        }

        return failures.Count == 0 ? ValidateOptionsResult.Success : ValidateOptionsResult.Fail(failures);
    }
}
