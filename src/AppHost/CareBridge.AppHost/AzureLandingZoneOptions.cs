using System.Text.RegularExpressions;
using Microsoft.Extensions.Configuration;

namespace CareBridge.AppHost;

/// <summary>
/// Settings of the Azure landing zone (#57, ADR-017), read from the <c>AzureLandingZone</c> configuration section.
/// They are used only when the AppHost is published (<c>aspire publish</c>, <c>aspire deploy</c>); <c>aspire run</c>
/// ignores them.
/// </summary>
/// <param name="Environment">
/// The environment name in Azure (<c>dev</c>, <c>demo</c>): the lowercased Aspire environment (<c>--environment</c>).
/// It appears in every resource name and in the <c>env</c> tag.
/// </param>
/// <param name="Owner">Value of the <c>owner</c> tag.</param>
/// <param name="CostCenter">Value of the <c>cost-center</c> tag.</param>
/// <param name="LogDailyCapGb">Daily ingestion cap of the Log Analytics workspace in GB (ADR-017, cost guardrail 4).</param>
/// <param name="DemoHoursStartUtc">
/// First hour (UTC, inclusive) of the demo hours: the hours in which the demo is meant to be up and the SLOs are measured
/// (#96, docs/architecture/05-quality-attributes.md).
/// </param>
/// <param name="DemoHoursEndUtc">Hour (UTC, exclusive) at which the demo hours end.</param>
/// <param name="DemoWeekdaysOnly">Demo hours are on Monday to Friday only; otherwise every day.</param>
/// <param name="WarmContextsDuringDemoHours">
/// Keep one replica of every context API running during demo hours (a KEDA cron scale rule, #97), so integration events
/// are consumed as they are published. Off by default: the context APIs then run only while they receive requests, and
/// events wait in their Service Bus subscriptions until then (ADR-017, "Scale to zero").
/// </param>
internal sealed partial record AzureLandingZoneOptions(
    string Environment,
    string Owner,
    string CostCenter,
    double LogDailyCapGb,
    int DemoHoursStartUtc = AzureLandingZoneOptions.DefaultDemoHoursStartUtc,
    int DemoHoursEndUtc = AzureLandingZoneOptions.DefaultDemoHoursEndUtc,
    bool DemoWeekdaysOnly = true,
    bool WarmContextsDuringDemoHours = false)
{
    /// <summary>The default start of the demo hours, 08:00 UTC.</summary>
    public const int DefaultDemoHoursStartUtc = 8;

    /// <summary>The default end of the demo hours, 20:00 UTC.</summary>
    public const int DefaultDemoHoursEndUtc = 20;

    public const string SectionName = "AzureLandingZone";

    /// <summary>The application prefix of every Azure resource name (<c>cb-&lt;env&gt;-&lt;type&gt;</c>).</summary>
    public const string NamePrefix = "cb";

    /// <summary>The value of the <c>app</c> tag.</summary>
    public const string AppTag = "carebridge";

    /// <summary>Reads the settings and validates the environment name.</summary>
    /// <param name="configuration">The AppHost configuration.</param>
    /// <param name="environmentName">The Aspire environment name (<c>builder.Environment.EnvironmentName</c>).</param>
    /// <returns>The settings.</returns>
    /// <exception cref="InvalidOperationException">The environment name cannot be used in Azure resource names.</exception>
    public static AzureLandingZoneOptions From(IConfiguration configuration, string environmentName)
    {
        var environment = environmentName.ToLowerInvariant();

        // The environment name is part of globally unique names with tight limits (Key Vault: 24 characters), so it is
        // kept short. 'aspire publish' without --environment uses "Production", which does not fit on purpose.
        if (!EnvironmentNamePattern().IsMatch(environment))
        {
            throw new InvalidOperationException(
                $"The Aspire environment '{environmentName}' cannot be used for Azure: pass --environment with 2-8 lowercase " +
                "letters or digits, starting with a letter, for example 'aspire publish --environment dev' (docs/deployment/azure.md).");
        }

        var section = configuration.GetSection(SectionName);

        var demoHoursStart = section.GetValue(nameof(DemoHoursStartUtc), DefaultDemoHoursStartUtc);
        var demoHoursEnd = section.GetValue(nameof(DemoHoursEndUtc), DefaultDemoHoursEndUtc);
        if (demoHoursStart < 0 || demoHoursEnd > 24 || demoHoursStart >= demoHoursEnd)
        {
            throw new InvalidOperationException(
                $"{SectionName}:{nameof(DemoHoursStartUtc)} ({demoHoursStart}) and {nameof(DemoHoursEndUtc)} ({demoHoursEnd}) must be " +
                "whole hours with 0 <= start < end <= 24.");
        }

        return new AzureLandingZoneOptions(
            Environment: environment,
            Owner: section.GetValue<string>(nameof(Owner)) ?? "unassigned",
            CostCenter: section.GetValue<string>(nameof(CostCenter)) ?? "unassigned",
            LogDailyCapGb: section.GetValue(nameof(LogDailyCapGb), 0.5),
            DemoHoursStartUtc: demoHoursStart,
            DemoHoursEndUtc: demoHoursEnd,
            DemoWeekdaysOnly: section.GetValue(nameof(DemoWeekdaysOnly), true),
            WarmContextsDuringDemoHours: section.GetValue(nameof(WarmContextsDuringDemoHours), false));
    }

    /// <summary>The tags of every resource: <c>app</c>, <c>env</c>, <c>owner</c> and <c>cost-center</c>.</summary>
    public IReadOnlyDictionary<string, string> Tags => new SortedDictionary<string, string>(StringComparer.Ordinal)
    {
        ["app"] = AppTag,
        ["env"] = Environment,
        ["owner"] = Owner,
        ["cost-center"] = CostCenter,
    };

    /// <summary>The name prefix of the environment's resources, <c>cb-&lt;env&gt;</c>.</summary>
    public string ResourceNamePrefix => $"{NamePrefix}-{Environment}";

    /// <summary>The resource group of the environment, <c>cb-&lt;env&gt;-rg</c>.</summary>
    public string ResourceGroup => $"{NamePrefix}-{Environment}-rg";

    [GeneratedRegex("^[a-z][a-z0-9]{1,7}$", RegexOptions.CultureInvariant)]
    private static partial Regex EnvironmentNamePattern();
}
