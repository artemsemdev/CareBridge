using System.Diagnostics;
using System.Diagnostics.Metrics;
using CareBridge.BuildingBlocks.Observability.Metrics;
using CareManagement.Domain.Cases;

namespace CareManagement.Api.Infrastructure.Telemetry;

/// <summary>
/// The context's telemetry names. The <see cref="ActivitySource"/> and the meter are both named
/// <c>CareBridge.CareManagement</c>, so ServiceDefaults exports them through its <c>CareBridge.*</c> wildcards without any
/// registration (docs/developer/observability.md).
/// </summary>
internal static class CareManagementTelemetry
{
    /// <summary>The name of the context's <see cref="ActivitySource"/> and meter.</summary>
    public const string Name = "CareBridge.CareManagement";

    /// <summary>The span attribute that carries the case's id. Ids are allowed in spans, never in metric tags.</summary>
    public const string CaseIdAttribute = "carebridge.case.id";

    /// <summary>The span attribute that carries the template of the case's care plan, for example <c>general@1</c>.</summary>
    public const string CarePlanTemplateAttribute = "carebridge.care_plan.template";

    /// <summary>Gets the context's spans: one per use case that is worth its own span in a trace.</summary>
    public static ActivitySource ActivitySource { get; } = new(Name);
}

/// <summary>
/// The context's domain metrics on the <c>CareBridge.CareManagement</c> meter. Instruments follow the metric conventions
/// (<c>carebridge.&lt;things&gt;.&lt;what happened&gt;</c>, UCUM units, bounded tag values), which
/// <see cref="CareBridgeMeterExtensions"/> checks when the meter is created.
/// </summary>
internal sealed class CareManagementMetrics
{
    /// <summary>The counter of cases opened at intake.</summary>
    public const string CasesOpened = "carebridge.cases.opened";

    /// <summary>The counter of case status changes after intake, tagged with the status the case moved to.</summary>
    public const string CasesTransitioned = "carebridge.cases.transitioned";

    private static readonly MetricTagKey CaseStatusTag = MetricTagKey.Create("carebridge.case.status");

    private readonly Counter<long> _casesOpened;
    private readonly Counter<long> _casesTransitioned;

    public CareManagementMetrics(IMeterFactory meterFactory)
    {
        var meter = meterFactory.CreateCareBridgeMeter(CareManagementTelemetry.Name);
        _casesOpened = meter.CreateCareBridgeCounter(CasesOpened, "{case}", "Cases opened at intake, each with an active care plan.");
        _casesTransitioned = meter.CreateCareBridgeCounter(CasesTransitioned, "{case}", "Case status changes after intake, by target status.");
    }

    /// <summary>Records an opened case, after its transaction committed.</summary>
    public void CaseOpened() => _casesOpened.Add(1);

    /// <summary>Records a case status change, after its transaction committed.</summary>
    /// <param name="to">The status the case moved to.</param>
    public void CaseTransitioned(CaseStatus to) => _casesTransitioned.Add(1, CaseStatusTag.With(to));
}
