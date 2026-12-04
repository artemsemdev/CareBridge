using System.Diagnostics;
using System.Diagnostics.Metrics;
using CareBridge.BuildingBlocks.Observability.Metrics;

namespace Audit.Api.Infrastructure.Telemetry;

/// <summary>
/// The context's telemetry names. The <see cref="ActivitySource"/> and the meter are both named
/// <c>CareBridge.Audit</c>, so ServiceDefaults exports them through its <c>CareBridge.*</c> wildcards without any
/// registration (docs/developer/observability.md).
/// </summary>
internal static class AuditTelemetry
{
    /// <summary>The name of the context's <see cref="ActivitySource"/> and meter.</summary>
    public const string Name = "CareBridge.Audit";

    /// <summary>The span attribute that carries the audited event's id. Ids are allowed in spans, never in metric tags.</summary>
    public const string EventIdAttribute = "carebridge.event.id";

    /// <summary>The span attribute that carries the audited event's type.</summary>
    public const string EventTypeAttribute = "carebridge.event.type";

    /// <summary>The span attribute that carries the sequence number of an appended record.</summary>
    public const string SequenceAttribute = "carebridge.audit_record.sequence";

    /// <summary>The span attribute that carries the number of records a verification checked.</summary>
    public const string VerifiedCountAttribute = "carebridge.audit_records.verified";

    /// <summary>Gets the context's spans: one per use case that is worth its own span in a trace.</summary>
    public static ActivitySource ActivitySource { get; } = new(Name);
}

/// <summary>
/// The context's metrics on the <c>CareBridge.Audit</c> meter. Instruments follow the metric conventions
/// (<c>carebridge.&lt;things&gt;.&lt;what happened&gt;</c>, UCUM units, bounded tag values), which
/// <see cref="CareBridgeMeterExtensions"/> checks when the meter is created.
/// </summary>
public sealed class AuditMetrics
{
    /// <summary>The counter of records appended to the chain.</summary>
    public const string RecordsAppended = "carebridge.audit_records.appended";

    /// <summary>The counter of chain verifications, by outcome.</summary>
    public const string ChainVerifications = "carebridge.audit_chain.verifications";

    private static readonly MetricTagKey OutcomeTag = MetricTagKey.Create("carebridge.audit_chain.outcome");

    private readonly Counter<long> _appended;

    private readonly Counter<long> _verifications;

    /// <summary>Creates the instruments.</summary>
    /// <param name="meterFactory">The meter factory.</param>
    public AuditMetrics(IMeterFactory meterFactory)
    {
        var meter = meterFactory.CreateCareBridgeMeter(AuditTelemetry.Name);
        _appended = meter.CreateCareBridgeCounter(RecordsAppended, "{record}", "Audit records appended to the hash chain.");
        _verifications = meter.CreateCareBridgeCounter(ChainVerifications, "{verification}", "Verifications of the audit hash chain, by outcome: intact or broken.");
    }

    /// <summary>Records an appended record, after its transaction committed.</summary>
    public void RecordAppended() => _appended.Add(1);

    /// <summary>Records a finished verification.</summary>
    /// <param name="outcome">Whether the chain held.</param>
    public void ChainVerified(ChainOutcome outcome) => _verifications.Add(1, OutcomeTag.With(outcome));
}

/// <summary>The outcome of a chain verification, as a metric tag.</summary>
public enum ChainOutcome
{
    /// <summary>Every record verified.</summary>
    Intact,

    /// <summary>A link is broken.</summary>
    Broken,
}
