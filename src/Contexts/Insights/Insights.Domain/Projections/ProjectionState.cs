namespace Insights.Domain.Projections;

/// <summary>
/// The projections in memory: what a rebuild computes from the event archive before it writes the shadow tables, and what
/// the unit and property tests compare. Applying an event merges its <see cref="ProjectionChanges"/> into the rows; an
/// event id seen before changes nothing, exactly as the archive's primary key makes the live consumer skip it.
/// </summary>
public sealed class ProjectionState
{
    private readonly HashSet<Guid> _applied = [];
    private readonly Dictionary<Guid, TimelineEntry> _timeline = [];
    private readonly Dictionary<Guid, CaseState> _cases = [];
    private readonly Dictionary<Guid, AlertState> _alerts = [];
    private readonly Dictionary<Guid, TaskState> _tasks = [];
    private readonly Dictionary<Guid, MilestoneState> _milestones = [];
    private readonly Dictionary<Guid, AppointmentState> _appointments = [];
    private readonly Dictionary<(DateOnly Day, Events.AlertSeverity Severity), AlertDayStats> _alertDays = [];

    /// <summary>Gets how many distinct events were applied.</summary>
    public int AppliedEvents => _applied.Count;

    /// <summary>Gets the timeline entries, by event id.</summary>
    public IReadOnlyDictionary<Guid, TimelineEntry> Timeline => _timeline;

    /// <summary>Gets the cases, by id.</summary>
    public IReadOnlyDictionary<Guid, CaseState> Cases => _cases;

    /// <summary>Gets the alerts, by id.</summary>
    public IReadOnlyDictionary<Guid, AlertState> Alerts => _alerts;

    /// <summary>Gets the tasks, by id.</summary>
    public IReadOnlyDictionary<Guid, TaskState> Tasks => _tasks;

    /// <summary>Gets the milestones, by id.</summary>
    public IReadOnlyDictionary<Guid, MilestoneState> Milestones => _milestones;

    /// <summary>Gets the appointments, by id.</summary>
    public IReadOnlyDictionary<Guid, AppointmentState> Appointments => _appointments;

    /// <summary>Gets the daily alert counts, by day and severity.</summary>
    public IReadOnlyDictionary<(DateOnly Day, Events.AlertSeverity Severity), AlertDayStats> AlertDays => _alertDays;

    /// <summary>Applies one event, unless an event with the same id was applied before.</summary>
    /// <param name="archived">The event.</param>
    /// <returns><see langword="true"/> when the event was new and applied.</returns>
    public bool Apply(Events.ArchivedEvent archived)
    {
        ArgumentNullException.ThrowIfNull(archived);

        if (!_applied.Add(archived.EventId))
        {
            return false;
        }

        var changes = Projector.Project(archived);
        if (changes.Timeline is { } entry)
        {
            _timeline[entry.EventId] = entry;
        }

        Merge(_cases, changes.Case, state => state.CaseId, CaseState.Merge);
        Merge(_alerts, changes.Alert, state => state.AlertId, AlertState.Merge);
        Merge(_tasks, changes.Task, state => state.TaskId, TaskState.Merge);
        foreach (var milestone in changes.Milestones)
        {
            Merge(_milestones, milestone, state => state.MilestoneId, MilestoneState.Merge);
        }

        Merge(_appointments, changes.Appointment, state => state.AppointmentId, AppointmentState.Merge);
        Merge(_alertDays, changes.AlertDay, stats => (stats.Day, stats.Severity), AlertDayStats.Merge);
        return true;
    }

    private static void Merge<TKey, TState>(Dictionary<TKey, TState> rows, TState? incoming, Func<TState, TKey> keyOf, Func<TState, TState, TState> merge)
        where TKey : notnull
        where TState : class
    {
        if (incoming is null)
        {
            return;
        }

        var key = keyOf(incoming);
        rows[key] = rows.TryGetValue(key, out var current) ? merge(current, incoming) : incoming;
    }
}
