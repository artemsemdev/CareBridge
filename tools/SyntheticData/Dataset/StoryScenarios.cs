namespace CareBridge.SyntheticData.Dataset;

/// <summary>
/// The named scenarios of the three story patients, which the walkthrough and the demo video follow
/// (docs/developer/demo-data.md). Each continues as the device simulator's scenario for the same patient: the history
/// ends where the live readings begin.
/// </summary>
internal static class StoryScenarios
{
    /// <summary>
    /// <c>PT-900001</c>, heart failure, discharged two days ago: the weight climbs 2.9 kg within a day and the systolic
    /// pressure reaches 146 mm[Hg]. Two alerts stay open, their follow-up tasks unassigned in the work queue. The device
    /// simulator's <c>deteriorating-heart-failure</c> continues it.
    /// </summary>
    public const string DeterioratingHeartFailure = "deteriorating-heart-failure";

    /// <summary>
    /// <c>PT-900002</c>, COPD, discharged five days ago: the oxygen saturation dips to 91 % on the second day; the alert is
    /// acknowledged, resolved with a note and its task completed; the readings recover and a pulmonology visit is booked
    /// for the plan's milestone. The device simulator's <c>stable</c> continues it.
    /// </summary>
    public const string CopdRecovery = "copd-recovery";

    /// <summary>
    /// <c>PT-900004</c>, type 2 diabetes, discharged two weeks ago: a low glucose reading on day five, resolved; then the
    /// readings stop for the last four days, and a coordinator's task to call the patient waits in the work queue. The
    /// device simulator's <c>missed-readings</c> continues it.
    /// </summary>
    public const string MissedReadings = "missed-readings";

    /// <summary>Gets the three scenarios, in patient reference order.</summary>
    public static IReadOnlyList<string> All { get; } = [DeterioratingHeartFailure, CopdRecovery, MissedReadings];
}
