using System.ComponentModel;
using CareBridge.BuildingBlocks.Api.Concurrency;
using Monitoring.Domain.Alerts;
using Monitoring.Domain.Rules;

namespace Monitoring.Api.Features.Shared;

/// <summary>
/// An alert as the API returns it: from the list, <c>GET /api/v1/alerts/{id}</c>, acknowledge, resolve and the batch. The
/// <c>etag</c> is the alert's version, the same value as the <c>ETag</c> header of <c>GET</c>, so a client can acknowledge
/// alerts straight from the list.
/// </summary>
/// <param name="Id">The alert id.</param>
/// <param name="CaseId">The case it is about.</param>
/// <param name="Type">What raised it.</param>
/// <param name="Severity">How urgent it is.</param>
/// <param name="Status">Where triage stands.</param>
/// <param name="Title">A short title.</param>
/// <param name="Description">A sentence for the clinician.</param>
/// <param name="RuleId">The rule of a threshold or trend alert.</param>
/// <param name="RuleVersion">The version of the rule's definition.</param>
/// <param name="ObservationCode">The LOINC code of the readings a rule alert is about.</param>
/// <param name="ObservationId">The observation that raised a rule alert.</param>
/// <param name="ObservationIds">Every observation whose hit the alert holds.</param>
/// <param name="Evidence">What the rule decided on.</param>
/// <param name="MilestoneId">The missed milestone of a missed-milestone alert.</param>
/// <param name="RaisedAt">When it was raised.</param>
/// <param name="LastOccurredAt">When its latest hit was evaluated.</param>
/// <param name="RepeatCount">How many later hits it absorbed.</param>
/// <param name="AcknowledgedAt">When it was acknowledged.</param>
/// <param name="AcknowledgedBy">Who acknowledged it.</param>
/// <param name="ResolvedAt">When it was resolved.</param>
/// <param name="ResolvedBy">Who resolved it.</param>
/// <param name="ResolutionNote">What was done about it.</param>
/// <param name="EscalatedAt">When it was escalated.</param>
/// <param name="EscalationDueAt">When an open Critical alert is (or was) due to escalate.</param>
/// <param name="Etag">The alert's version.</param>
internal sealed record AlertResponse(
    Guid Id,
    Guid CaseId,
    [property: Description("What raised the alert: threshold (one abnormal reading), trend (a change over a case's readings) or missedMilestone.")]
    AlertType Type,
    [property: Description("How urgent the alert is: low, medium, high or critical.")]
    Severity Severity,
    [property: Description("Where triage stands: open, acknowledged or resolved.")]
    AlertStatus Status,
    [property: Description("A short title for the queue, for example High heart rate.")]
    string Title,
    [property: Description("A sentence for the clinician; for a rule alert it states the reading and the limit.")]
    string Description,
    [property: Description("The rule of a threshold or trend alert, for example threshold.heart-rate.")]
    string? RuleId,
    [property: Description("The version of the rule's definition that raised the alert.")]
    int? RuleVersion,
    [property: Description("The LOINC code of the readings a rule alert is about.")]
    string? ObservationCode,
    [property: Description("The observation that raised a rule alert: the reading, or the latest reading of the trend.")]
    Guid? ObservationId,
    [property: Description("Every observation whose hit the alert holds: the raising one, then the repeats.")]
    IReadOnlyList<Guid> ObservationIds,
    [property: Description("What the rule decided on: the readings, the limit and, for a trend, the change and the window.")]
    AlertEvidenceResponse? Evidence,
    [property: Description("The missed care-plan milestone of a missedMilestone alert.")]
    Guid? MilestoneId,
    [property: Description("When the alert was raised, in UTC.")]
    DateTimeOffset RaisedAt,
    [property: Description("When its latest hit was evaluated, in UTC: raisedAt until a repeat.")]
    DateTimeOffset LastOccurredAt,
    [property: Description("How many later hits of the same rule the alert absorbed instead of raising new alerts.")]
    int RepeatCount,
    [property: Description("When the alert was acknowledged; absent if it never was, also when it was resolved directly.")]
    DateTimeOffset? AcknowledgedAt,
    [property: Description("The subject of the user who acknowledged it.")]
    string? AcknowledgedBy,
    [property: Description("When the alert was resolved.")]
    DateTimeOffset? ResolvedAt,
    [property: Description("The subject of the user who resolved it.")]
    string? ResolvedBy,
    [property: Description("What was done about the alert, 1 to 1000 characters.")]
    string? ResolutionNote,
    [property: Description("When the alert was escalated: a critical alert nobody acknowledged within the SLA. It stays open.")]
    DateTimeOffset? EscalatedAt,
    [property: Description("When an open critical alert escalates (or escalated) unless acknowledged: raisedAt plus the critical acknowledgement SLA. Null for every other alert.")]
    DateTimeOffset? EscalationDueAt,
    [property: Description("The alert's version, the same value as the ETag header: send it in If-Match (or a batch item's etag) to change the alert.")]
    string Etag)
{
    /// <summary>
    /// A divisor that leaves a decimal's value unchanged and drops its trailing zeros (see <see cref="ObservationResponse"/>).
    /// </summary>
    private const decimal TrailingZeros = 1.000000000000000000000000000000000m;

    /// <summary>Maps an alert and its version.</summary>
    /// <param name="alert">The alert.</param>
    /// <param name="version">The version of its row (<c>xmin</c>).</param>
    /// <param name="criticalAcknowledgementSla">
    /// The configured SLA (<c>Monitoring:Alerts:CriticalAcknowledgementSla</c>), for <see cref="EscalationDueAt"/>: the
    /// queue counts down to it. The escalation itself was scheduled with the SLA at raise time.
    /// </param>
    /// <returns>The representation.</returns>
    public static AlertResponse From(Alert alert, uint version, TimeSpan criticalAcknowledgementSla)
    {
        ArgumentNullException.ThrowIfNull(alert);

        return new AlertResponse(
            alert.Id,
            alert.CaseId,
            alert.Type,
            alert.Severity,
            alert.Status,
            alert.Title,
            alert.Description,
            alert.RuleId,
            alert.RuleVersion,
            alert.ObservationCode,
            alert.ObservationId,
            [.. alert.ObservationIds],
            alert.Evidence is { } evidence ? AlertEvidenceResponse.From(evidence) : null,
            alert.MilestoneId,
            alert.RaisedAt,
            alert.LastOccurredAt,
            alert.RepeatCount,
            alert.AcknowledgedAt,
            alert.AcknowledgedBy,
            alert.ResolvedAt,
            alert.ResolvedBy,
            alert.ResolutionNote,
            alert.EscalatedAt,
            alert.Status == AlertStatus.Open ? alert.EscalationDueAt(criticalAcknowledgementSla) : null,
            EntityTags.FromVersion(version));
    }

    /// <summary>Drops a decimal's trailing zeros.</summary>
    /// <param name="value">The value.</param>
    /// <returns>The same value, at its smallest scale.</returns>
    internal static decimal Normalize(decimal value) => value / TrailingZeros;
}

/// <summary>What the rule decided on.</summary>
/// <param name="Readings">The readings, oldest first.</param>
/// <param name="Limit">The limit that was crossed.</param>
/// <param name="Change">The change a trend rule measured.</param>
/// <param name="WindowStart">The start of a trend's window.</param>
/// <param name="WindowEnd">The end of a trend's window.</param>
internal sealed record AlertEvidenceResponse(
    [property: Description("The readings, oldest first: the one reading of a threshold alert; the lowest and the latest reading of a trend.")]
    IReadOnlyList<AlertEvidenceReadingResponse> Readings,
    [property: Description("The limit that was crossed, in the readings' unit: a band's limit, or the largest rise a trend allows.")]
    decimal Limit,
    [property: Description("The change a trend measured: the latest reading minus the lowest one in the window.")]
    decimal? Change,
    [property: Description("The start of a trend's window, in UTC.")]
    DateTimeOffset? WindowStart,
    [property: Description("The end of a trend's window, in UTC: the latest reading's effective time.")]
    DateTimeOffset? WindowEnd)
{
    /// <summary>Maps the evidence.</summary>
    /// <param name="evidence">The evidence.</param>
    /// <returns>The representation.</returns>
    public static AlertEvidenceResponse From(AlertEvidence evidence) => new(
        [.. evidence.Readings.Select(reading => new AlertEvidenceReadingResponse(
            reading.ObservationId, AlertResponse.Normalize(reading.Value), reading.Unit, reading.EffectiveAt))],
        AlertResponse.Normalize(evidence.Limit),
        evidence.Change is { } change ? AlertResponse.Normalize(change) : null,
        evidence.WindowStart,
        evidence.WindowEnd);
}

/// <summary>One reading in the evidence.</summary>
/// <param name="ObservationId">The observation.</param>
/// <param name="Value">The value.</param>
/// <param name="Unit">The UCUM unit.</param>
/// <param name="EffectiveAt">When it was taken.</param>
internal sealed record AlertEvidenceReadingResponse(
    Guid ObservationId,
    [property: Description("The value, in unit, without trailing zeros.")]
    decimal Value,
    [property: Description("The UCUM unit of the value.")]
    string Unit,
    [property: Description("When the reading was taken, in UTC.")]
    DateTimeOffset EffectiveAt);
