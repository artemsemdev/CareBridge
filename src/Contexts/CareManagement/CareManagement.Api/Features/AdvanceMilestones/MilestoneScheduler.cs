using CareManagement.Api.Infrastructure.Telemetry;
using Microsoft.Extensions.Options;

namespace CareManagement.Api.Features.AdvanceMilestones;

/// <summary>
/// One run of the milestone scheduler: reads the plans with milestones that should move (<see cref="DueMilestonesQuery"/>)
/// in batches and advances each in its own scope and transaction (<see cref="AdvanceCarePlanHandler"/>), until no plan
/// is left that this run has not handled. <see cref="MilestoneSchedulerService"/> runs it on a timer; the tests call it
/// with a fake clock.
/// </summary>
internal sealed partial class MilestoneScheduler(
    IServiceScopeFactory scopeFactory,
    IOptions<MilestoneSchedulerOptions> options,
    ILogger<MilestoneScheduler> logger)
{
    /// <summary>Moves every milestone that should move at <paramref name="now"/>.</summary>
    /// <param name="now">The current instant, from the scheduler's clock.</param>
    /// <param name="cancellationToken">A cancellation token.</param>
    /// <returns>How many plans were advanced, and how many were skipped because they changed concurrently.</returns>
    public async Task<MilestoneSchedulerRun> RunOnceAsync(DateTimeOffset now, CancellationToken cancellationToken)
    {
        var settings = options.Value;
        var today = MilestoneSchedule.Today(now);

        using var activity = CareManagementTelemetry.ActivitySource.StartActivity("AdvanceMilestones");

        // Every plan is handled at most once per run: a skipped plan waits for the next run, so a plan that keeps
        // changing cannot keep this run busy.
        var handled = new HashSet<Guid>();
        var (advanced, skipped) = (0, 0);
        while (true)
        {
            IReadOnlyList<DueCarePlan> batch;
            await using (var scope = scopeFactory.CreateAsyncScope())
            {
                batch = await scope.ServiceProvider.GetRequiredService<DueMilestonesQuery>()
                    .FindAsync(today, settings.GracePeriodDays, settings.BatchSize, handled, cancellationToken);
            }

            foreach (var plan in batch)
            {
                handled.Add(plan.CarePlanId);

                // A scope per plan: a fresh DbContext and outbox for each transaction, also after a failed save.
                await using var scope = scopeFactory.CreateAsyncScope();
                var result = await scope.ServiceProvider.GetRequiredService<AdvanceCarePlanHandler>()
                    .HandleAsync(plan, now, settings.GracePeriodDays, cancellationToken);
                switch (result)
                {
                    case AdvanceCarePlanResult.Advanced:
                        advanced++;
                        break;
                    case AdvanceCarePlanResult.Skipped:
                        skipped++;
                        LogPlanSkipped(plan.CarePlanId);
                        break;
                }
            }

            if (batch.Count < settings.BatchSize)
            {
                break;
            }
        }

        activity?.SetTag(CareManagementTelemetry.CarePlansChangedAttribute, advanced);
        activity?.SetTag(CareManagementTelemetry.CarePlansSkippedAttribute, skipped);
        if (advanced > 0 || skipped > 0)
        {
            LogRunCompleted(today, advanced, skipped);
        }

        return new MilestoneSchedulerRun(advanced, skipped);
    }

    [LoggerMessage(Level = LogLevel.Debug, Message = "Care plan {CarePlanId} changed while the milestone scheduler advanced it; the next run reads it again.")]
    private partial void LogPlanSkipped(Guid carePlanId);

    [LoggerMessage(Level = LogLevel.Information, Message = "The milestone scheduler advanced {Advanced} care plan(s) for {Today} (UTC) and skipped {Skipped} that changed concurrently.")]
    private partial void LogRunCompleted(DateOnly today, int advanced, int skipped);
}

/// <summary>What one scheduler run did.</summary>
/// <param name="Advanced">Plans whose milestones moved.</param>
/// <param name="Skipped">Plans that changed concurrently and were left for the next run.</param>
internal sealed record MilestoneSchedulerRun(int Advanced, int Skipped);
