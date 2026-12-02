using System.Diagnostics.Metrics;
using CareBridge.BuildingBlocks.Observability.Metrics;
using CareBridge.Shared.Contracts.Enums;

namespace CareBridge.Shared.Infrastructure.Telemetry;

/// <summary>
/// The domain metrics the v0.6 services record (#42, docs/developer/observability.md). Meters and instruments use the
/// names of the v2 bounded contexts that replace these services, so dashboards and alerts keep working across the
/// cutovers: the v2 context records the same instrument under the same meter.
/// </summary>
/// <remarks>
/// Tags are enum values only (bounded cardinality, no PHI). The task SLA breach counter
/// (<c>carebridge.tasks.sla_breached</c>) has no source in v0.6, where tasks have no due date; it arrives with the
/// coordination context (#77).
/// </remarks>
public sealed class DomainMetrics
{
    /// <summary>The care-management meter (v0.6 Case Service; v2 care-management context).</summary>
    public const string CareManagementMeterName = "CareBridge.CareManagement";

    /// <summary>The monitoring meter (v0.6 Observation Service and Care-Gap Engine; v2 monitoring context).</summary>
    public const string MonitoringMeterName = "CareBridge.Monitoring";

    /// <summary>Cases opened, counted when the case is saved.</summary>
    public const string CasesOpened = "carebridge.cases.opened";

    /// <summary>Observations ingested (duplicates excluded), tagged with the observation type.</summary>
    public const string ObservationsIngested = "carebridge.observations.ingested";

    /// <summary>Alerts raised, tagged with severity and alert type.</summary>
    public const string AlertsRaised = "carebridge.alerts.raised";

    /// <summary>The observation type tag, an <see cref="ObservationType"/> name.</summary>
    public static readonly MetricTagKey ObservationTypeTag = MetricTagKey.Create("carebridge.observation.type");

    /// <summary>The alert severity tag, a <see cref="Severity"/> name.</summary>
    public static readonly MetricTagKey AlertSeverityTag = MetricTagKey.Create("carebridge.alert.severity");

    /// <summary>The alert type tag, an <see cref="AlertType"/> name.</summary>
    public static readonly MetricTagKey AlertTypeTag = MetricTagKey.Create("carebridge.alert.type");

    private readonly Counter<long> _casesOpened;
    private readonly Counter<long> _observationsIngested;
    private readonly Counter<long> _alertsRaised;

    public DomainMetrics(IMeterFactory meterFactory)
    {
        ArgumentNullException.ThrowIfNull(meterFactory);

        var careManagement = meterFactory.CreateCareBridgeMeter(CareManagementMeterName);
        var monitoring = meterFactory.CreateCareBridgeMeter(MonitoringMeterName);

        _casesOpened = careManagement.CreateCareBridgeCounter(CasesOpened, "{case}", "Care cases opened after a discharge.");
        _observationsIngested = monitoring.CreateCareBridgeCounter(ObservationsIngested, "{observation}", "Observations ingested, excluding idempotent duplicates.");
        _alertsRaised = monitoring.CreateCareBridgeCounter(AlertsRaised, "{alert}", "Care-gap alerts raised, by severity and type.");
    }

    public void CaseOpened() => _casesOpened.Add(1);

    public void ObservationIngested(ObservationType type) => _observationsIngested.Add(1, ObservationTypeTag.With(type));

    public void AlertRaised(Severity severity, AlertType type) =>
        _alertsRaised.Add(1, AlertSeverityTag.With(severity), AlertTypeTag.With(type));
}
