using CareBridge.BuildingBlocks.Api.Concurrency;
using CareManagement.Api.Features.Shared;
using CareManagement.Domain.CarePlans;
using CareManagement.Domain.Common;

namespace CareManagement.Api.Features.SkipMilestone;

/// <summary>
/// Skips a milestone of a case's current care plan through <see cref="CarePlan.SkipMilestone"/>, under the optimistic
/// concurrency of <see cref="MilestoneCommandRunner"/>. Skipping is not idempotent in the domain: skipping a skipped
/// milestone is a <c>409</c>, so a stale <c>If-Match</c> is always a <c>412</c>.
/// </summary>
internal sealed class SkipMilestoneHandler(MilestoneCommandRunner runner)
{
    public Task<MilestoneCommandResult> HandleAsync(
        Guid caseId,
        Guid milestoneId,
        SkipMilestoneRequest request,
        Func<string, IfMatchResult> checkIfMatch,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(request);

        var command = new MilestoneCommand(
            "SkipMilestone",
            caseId,
            milestoneId,
            Apply: (plan, now) => Reason.Create(request.Reason) switch
            {
                Reason reason => plan.SkipMilestone(milestoneId, reason, now).Error,
                DomainError error => error,
            },
            IsAlreadyApplied: _ => false);

        return runner.RunAsync(command, checkIfMatch, cancellationToken);
    }
}
