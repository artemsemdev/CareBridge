namespace Insights.Domain.Projections;

/// <summary>
/// The version of the projection logic. Bump it in the same change as anything that changes what a projection holds for
/// the same events: <see cref="Projector"/>, a merge, a summary text, the tie-break order of a vocabulary enum or a table's
/// columns. The migrator compares it with the version of the last rebuild and rebuilds the projections from the event
/// archive when they differ, so a deployed change never leaves rows written by the old logic behind.
/// </summary>
public static class ProjectionVersion
{
    /// <summary>The current version: 2 counts a raised alert on the day of its reading (#306).</summary>
    public const int Current = 2;
}
