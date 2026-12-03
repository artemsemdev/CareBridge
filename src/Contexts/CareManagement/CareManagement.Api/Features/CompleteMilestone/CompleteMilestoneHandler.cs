using CareBridge.BuildingBlocks.Api.Concurrency;
using CareManagement.Api.Features.Shared;
using CareManagement.Domain.CarePlans;
using CareManagement.Domain.Common;

namespace CareManagement.Api.Features.CompleteMilestone;

/// <summary>
/// Completes a milestone of a case's current care plan through <see cref="CarePlan.CompleteMilestone"/>, under the
/// optimistic concurrency of <see cref="MilestoneCommandRunner"/>. The domain's <see cref="AlreadyCompleted"/> is a
/// success that changes nothing, and a completed milestone counts as already applied when <c>If-Match</c> is stale.
/// </summary>
internal sealed class CompleteMilestoneHandler(MilestoneCommandRunner runner)
{
    public Task<MilestoneCommandResult> HandleAsync(
        Guid caseId,
        Guid milestoneId,
        CompleteMilestoneRequest? request,
        Func<string, IfMatchResult> checkIfMatch,
        CancellationToken cancellationToken)
    {
        var command = new MilestoneCommand(
            "CompleteMilestone",
            caseId,
            milestoneId,
            Apply: (plan, now) => CompleteMilestoneRequest.ToSource(request) switch
            {
                MilestoneSource source => plan.CompleteMilestone(milestoneId, source, now) switch
                {
                    CompletionRecorded or AlreadyCompleted => null,
                    DomainError error => error,
                },
                DomainError error => error,
            },
            IsAlreadyApplied: plan => plan.Milestones.Any(milestone =>
                milestone.Id == milestoneId && milestone.Status == MilestoneStatus.Completed));

        return runner.RunAsync(command, checkIfMatch, cancellationToken);
    }
}
