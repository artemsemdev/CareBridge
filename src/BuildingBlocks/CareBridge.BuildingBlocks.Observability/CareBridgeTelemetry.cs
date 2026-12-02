namespace CareBridge.BuildingBlocks.Observability;

/// <summary>
/// The names CareBridge telemetry is published under. Every <see cref="System.Diagnostics.ActivitySource"/> and
/// <see cref="System.Diagnostics.Metrics.Meter"/> that CareBridge code creates is named <c>CareBridge.&lt;Area&gt;</c>,
/// for example <c>CareBridge.Monitoring</c>, so ServiceDefaults registers all of them with one wildcard and they reach
/// the Aspire dashboard without per-service wiring.
/// </summary>
public static class CareBridgeTelemetry
{
    /// <summary>The first segment of every CareBridge <c>ActivitySource</c> and <c>Meter</c> name.</summary>
    public const string NamePrefix = "CareBridge";

    /// <summary>Matches every CareBridge <c>ActivitySource</c>; ServiceDefaults passes it to <c>AddSource</c>.</summary>
    public const string ActivitySourceWildcard = NamePrefix + ".*";

    /// <summary>Matches every CareBridge <c>Meter</c>; ServiceDefaults passes it to <c>AddMeter</c>.</summary>
    public const string MeterWildcard = NamePrefix + ".*";
}
