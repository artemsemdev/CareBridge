namespace CareManagement.Api.Features.AdvanceMilestones;

/// <summary>
/// The milestone scheduler's settings, bound from <c>CareManagement:MilestoneScheduler</c> and checked at start-up. The
/// defaults are in <c>appsettings.json</c> as well, so the configuration shows them.
/// </summary>
internal sealed class MilestoneSchedulerOptions
{
    /// <summary>The configuration section.</summary>
    public const string SectionName = "CareManagement:MilestoneScheduler";

    /// <summary>
    /// Gets or sets a value indicating whether the scheduler runs in this host. The API tests switch it off and drive
    /// <see cref="MilestoneScheduler.RunOnceAsync"/> themselves with a fake clock.
    /// </summary>
    public bool Enabled { get; set; } = true;

    /// <summary>Gets or sets the time between two runs; 1 second to 1 day. The first run starts with the host.</summary>
    public TimeSpan Interval { get; set; } = TimeSpan.FromMinutes(15);

    /// <summary>
    /// Gets or sets how many whole days a due milestone stays due after its due date before it counts as missed; 0 to
    /// 30. With 2, a milestone due on 1 December is missed from 4 December (UTC).
    /// </summary>
    public int GracePeriodDays { get; set; } = 2;

    /// <summary>Gets or sets how many care plans one query of a run loads; 1 to 500. Each plan is saved in its own transaction.</summary>
    public int BatchSize { get; set; } = 25;

    /// <summary>Checks the settings.</summary>
    /// <returns><see langword="true"/> when every setting is in range.</returns>
    public bool IsValid() =>
        Interval >= TimeSpan.FromSeconds(1) && Interval <= TimeSpan.FromDays(1)
        && GracePeriodDays is >= 0 and <= 30
        && BatchSize is >= 1 and <= 500;
}
