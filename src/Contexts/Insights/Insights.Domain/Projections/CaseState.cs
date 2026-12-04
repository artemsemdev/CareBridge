using Insights.Domain.Events;

namespace Insights.Domain.Projections;

/// <summary>
/// What insights knows about one case (table <c>case_state</c>): its discharge date, its current status and when it was
/// readmitted, from care-management's case events. The dashboard counts active cases and computes the readmission risk
/// proxy from these rows.
/// </summary>
/// <param name="CaseId">The case.</param>
/// <param name="DischargedOn">The discharge date, from <c>case-opened</c>.</param>
/// <param name="OpenedAt">When the case was opened.</param>
/// <param name="Status">The latest status; <see langword="null"/> until a case event with a status arrived.</param>
/// <param name="StatusChangedAt">When <paramref name="Status"/> was set.</param>
/// <param name="ReadmittedAt">The first time the case became <see cref="CaseStatus.Readmitted"/>.</param>
public sealed record CaseState(
    Guid CaseId,
    DateOnly? DischargedOn,
    DateTimeOffset? OpenedAt,
    CaseStatus? Status,
    DateTimeOffset? StatusChangedAt,
    DateTimeOffset? ReadmittedAt)
{
    /// <summary>The statuses of a case in follow-up: what the dashboard counts as active.</summary>
    public static IReadOnlyList<CaseStatus> ActiveStatuses { get; } = [CaseStatus.Open, CaseStatus.Active, CaseStatus.OnHold];

    /// <summary>Gets a value indicating whether the case is in follow-up.</summary>
    public bool IsActive => Status is { } status && ActiveStatuses.Contains(status);

    /// <summary>Merges two partial states of the same case (a join: commutative, associative and idempotent).</summary>
    /// <param name="left">One state.</param>
    /// <param name="right">The other.</param>
    /// <returns>The merged state.</returns>
    public static CaseState Merge(CaseState left, CaseState right)
    {
        ArgumentNullException.ThrowIfNull(left);
        ArgumentNullException.ThrowIfNull(right);

        var status = Join.LastWriterWins((left.Status, left.StatusChangedAt), (right.Status, right.StatusChangedAt));
        return new CaseState(
            left.CaseId,
            Join.Known(left.DischargedOn, right.DischargedOn),
            Join.Earliest(left.OpenedAt, right.OpenedAt),
            status.Value,
            status.At,
            Join.Earliest(left.ReadmittedAt, right.ReadmittedAt));
    }
}
