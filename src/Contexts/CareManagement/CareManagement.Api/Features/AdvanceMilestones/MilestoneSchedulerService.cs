using Microsoft.Extensions.Options;

namespace CareManagement.Api.Features.AdvanceMilestones;

/// <summary>
/// The hosted milestone scheduler: a <see cref="MilestoneScheduler"/> run when the host starts and then every
/// <see cref="MilestoneSchedulerOptions.Interval"/> on a <see cref="PeriodicTimer"/> driven by <see cref="TimeProvider"/>,
/// so tests move it with a fake clock. Every replica of the API runs it: optimistic concurrency, not a lock or a leader,
/// keeps two runs from overwriting each other (<see cref="AdvanceCarePlanHandler"/>). A failed run is logged and the next
/// interval tries again; it never stops the host. Switched off with <c>CareManagement:MilestoneScheduler:Enabled=false</c>.
/// </summary>
internal sealed partial class MilestoneSchedulerService(
    MilestoneScheduler scheduler,
    IOptions<MilestoneSchedulerOptions> options,
    TimeProvider clock,
    ILogger<MilestoneSchedulerService> logger) : BackgroundService
{
    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        if (!options.Value.Enabled)
        {
            LogDisabled();
            return;
        }

        using var timer = new PeriodicTimer(options.Value.Interval, clock);
        do
        {
            try
            {
                _ = await scheduler.RunOnceAsync(clock.GetUtcNow(), stoppingToken).ConfigureAwait(false);
            }
            catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
            {
                return;
            }
#pragma warning disable CA1031 // The scheduler must never stop the host; the next interval tries again.
            catch (Exception exception)
#pragma warning restore CA1031
            {
                LogRunFailed(exception);
            }
        }
        while (await timer.WaitForNextTickAsync(stoppingToken).ConfigureAwait(false));
    }

    [LoggerMessage(Level = LogLevel.Information, Message = "The milestone scheduler is disabled (CareManagement:MilestoneScheduler:Enabled).")]
    private partial void LogDisabled();

    [LoggerMessage(Level = LogLevel.Warning, Message = "The milestone scheduler run failed; trying again at the next interval.")]
    private partial void LogRunFailed(Exception exception);
}
