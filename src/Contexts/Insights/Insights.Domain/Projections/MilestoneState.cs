using Insights.Domain.Events;

namespace Insights.Domain.Projections;

/// <summary>
/// What insights knows about one care-plan milestone (table <c>milestone_state</c>): planned by <c>care-plan-activated</c>,
/// then completed, skipped or missed. A missed milestone that is completed late (#241) is completed: the later fact wins.
/// </summary>
/// <param name="MilestoneId">The milestone.</param>
/// <param name="CaseId">Its case.</param>
/// <param name="CarePlanId">Its care plan.</param>
/// <param name="MilestoneCode">Its code in the care-plan template.</param>
/// <param name="DueOn">Its due date.</param>
/// <param name="Status">The latest status.</param>
/// <param name="StatusChangedAt">When <paramref name="Status"/> was set.</param>
public sealed record MilestoneState(
    Guid MilestoneId,
    Guid CaseId,
    Guid? CarePlanId,
    string? MilestoneCode,
    DateOnly? DueOn,
    MilestoneStatus? Status,
    DateTimeOffset? StatusChangedAt)
{
    /// <summary>Merges two partial states of the same milestone (a join: commutative, associative and idempotent).</summary>
    /// <param name="left">One state.</param>
    /// <param name="right">The other.</param>
    /// <returns>The merged state.</returns>
    public static MilestoneState Merge(MilestoneState left, MilestoneState right)
    {
        ArgumentNullException.ThrowIfNull(left);
        ArgumentNullException.ThrowIfNull(right);

        var status = Join.LastWriterWins((left.Status, left.StatusChangedAt), (right.Status, right.StatusChangedAt));
        return new MilestoneState(
            left.MilestoneId,
            Join.Known<Guid>(left.CaseId, right.CaseId) ?? left.CaseId,
            Join.Known(left.CarePlanId, right.CarePlanId),
            Join.Known(left.MilestoneCode, right.MilestoneCode),
            Join.Known(left.DueOn, right.DueOn),
            status.Value,
            status.At);
    }
}
