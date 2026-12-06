using System.Globalization;
using System.Text;
using Insights.Domain.Events;
using Insights.Domain.Projections;

namespace Insights.Domain.Tests.Support;

/// <summary>Synthetic events and scenarios: fixed instants, generated ids, no personal data.</summary>
internal static class Synthetic
{
    /// <summary>The instant the scenarios start at.</summary>
    public static readonly DateTimeOffset Start = new(2026, 11, 1, 8, 0, 0, TimeSpan.Zero);

    /// <summary>The coordinators tasks are assigned to.</summary>
    public static readonly Guid[] Coordinators =
    [
        Guid.Parse("6a1f2c3d-4e5f-4a6b-8c7d-9e0f1a2b3c4d"),
        Guid.Parse("7b2a3d4e-5f6a-4b7c-9d8e-0f1a2b3c4d5e"),
        Guid.Parse("8c3b4e5f-6a7b-4c8d-8e9f-1a2b3c4d5e6f"),
    ];

    /// <summary>Wraps an event with a new id.</summary>
    /// <param name="careEvent">The event.</param>
    /// <returns>The archived event.</returns>
    public static ArchivedEvent Archived(CareEvent careEvent) => new(Guid.CreateVersion7(), careEvent);

    /// <summary>Applies events in order to a new state.</summary>
    /// <param name="events">The events.</param>
    /// <returns>The state.</returns>
    public static ProjectionState Apply(IEnumerable<ArchivedEvent> events)
    {
        var state = new ProjectionState();
        foreach (var archived in events)
        {
            state.Apply(archived);
        }

        return state;
    }

    /// <summary>A canonical text of every projection row, for comparing two states.</summary>
    /// <param name="state">The state.</param>
    /// <returns>The text.</returns>
    public static string Snapshot(ProjectionState state)
    {
        var text = new StringBuilder();
        void Rows<TKey, TRow>(string table, IReadOnlyDictionary<TKey, TRow> rows)
            where TKey : notnull
        {
            foreach (var row in rows.Values.Select(row => row!.ToString()).Order(StringComparer.Ordinal))
            {
                text.Append(table).Append(' ').AppendLine(row);
            }
        }

        Rows("timeline", state.Timeline);
        Rows("case", state.Cases);
        Rows("alert", state.Alerts);
        Rows("task", state.Tasks);
        Rows("milestone", state.Milestones);
        Rows("appointment", state.Appointments);
        Rows("alert-day", state.AlertDays);
        return text.ToString();
    }

    /// <summary>
    /// A realistic event history of a few cases, the same for the same seed: cases opened and moved through their statuses,
    /// care plans with milestones completed, skipped or missed, observations, alerts raised and taken through their
    /// lifecycle, tasks created, assigned, worked and completed, appointments booked and kept or missed, and notifications.
    /// </summary>
    /// <param name="seed">The seed.</param>
    /// <param name="cases">How many cases.</param>
    /// <returns>The events, in the order they happened.</returns>
    public static IReadOnlyList<ArchivedEvent> Scenario(int seed, int cases = 3)
    {
        var random = new Random(seed);
        var events = new List<ArchivedEvent>();
        Guid NewId()
        {
            Span<byte> bytes = stackalloc byte[16];
            random.NextBytes(bytes);
            return new Guid(bytes);
        }

        void Add(CareEvent careEvent) => events.Add(new ArchivedEvent(NewId(), careEvent));
        DateTimeOffset At(int minutes) => Start.AddMinutes(minutes);

        for (var index = 0; index < cases; index++)
        {
            var caseId = NewId();
            var t = random.Next(0, 600);
            var dischargedOn = DateOnly.FromDateTime(Start.UtcDateTime).AddDays(-random.Next(0, 45));
            Add(new CaseOpened(caseId, dischargedOn, At(t)));
            var status = CaseStatus.Open;
            foreach (var next in new[] { CaseStatus.Active, CaseStatus.OnHold, CaseStatus.Active, random.Next(3) == 0 ? CaseStatus.Readmitted : CaseStatus.Closed }.Take(random.Next(0, 5)))
            {
                t += random.Next(1, 2_000);
                Add(new CaseStatusChanged(caseId, next, status, At(t)));
                status = next;
            }

            var carePlanId = NewId();
            var milestones = Enumerable.Range(0, random.Next(1, 4))
                .Select(number => new PlannedMilestone(NewId(), $"milestone-{number}", dischargedOn.AddDays(random.Next(1, 30))))
                .ToList();
            Add(new CarePlanActivated(carePlanId, caseId, "post-discharge-chf", 1, milestones, At(t + 1)));
            foreach (var milestone in milestones)
            {
                var when = At(t + random.Next(2, 5_000));
                switch (random.Next(4))
                {
                    case 0:
                        Add(new MilestoneCompleted(milestone.MilestoneId, carePlanId, caseId, milestone.MilestoneCode, (CompletionSource)random.Next(3), when));
                        break;
                    case 1:
                        Add(new MilestoneSkipped(milestone.MilestoneId, carePlanId, caseId, milestone.MilestoneCode, when));
                        break;
                    case 2:
                        Add(new MilestoneMissed(milestone.MilestoneId, carePlanId, caseId, milestone.MilestoneCode, milestone.DueOn, when));
                        break;
                }
            }

            for (var observation = random.Next(0, 3); observation > 0; observation--)
            {
                var when = At(t + random.Next(0, 3_000));
                Add(new ObservationRecorded(NewId(), caseId, "59408-5", when.AddMinutes(-1), when));
            }

            for (var alert = random.Next(0, 4); alert > 0; alert--)
            {
                var alertId = NewId();
                var severity = (AlertSeverity)random.Next(4);
                var raisedAt = At(t + random.Next(0, 3_000));
                // Most readings are a few minutes old when their alert is raised, some days old (a late batch), some unknown.
                DateTimeOffset? effectiveAt = random.Next(4) switch
                {
                    0 => null,
                    1 => raisedAt.AddMinutes(-random.Next(60, 14_400)),
                    _ => raisedAt.AddMinutes(-random.Next(0, 10)),
                };
                Add(new AlertRaised(alertId, caseId, AlertType.Threshold, severity, raisedAt, "threshold.oxygen-saturation", EffectiveAt: effectiveAt));
                DateTimeOffset? acknowledgedAt = random.Next(2) == 0 ? raisedAt.AddMinutes(random.Next(1, 60)) : null;
                DateTimeOffset? escalatedAt = random.Next(3) == 0 ? raisedAt.AddMinutes(random.Next(15, 90)) : null;
                if (escalatedAt is { } escalated)
                {
                    Add(new AlertEscalated(alertId, caseId, AlertType.Threshold, severity, raisedAt, escalated, "threshold.oxygen-saturation"));
                }

                if (acknowledgedAt is { } acknowledged)
                {
                    Add(new AlertAcknowledged(alertId, caseId, AlertType.Threshold, severity, raisedAt, acknowledged, "threshold.oxygen-saturation", EscalatedAt: escalatedAt));
                }

                if (random.Next(2) == 0)
                {
                    Add(new AlertResolved(
                        alertId, caseId, AlertType.Threshold, severity, raisedAt, raisedAt.AddMinutes(random.Next(90, 900)), "threshold.oxygen-saturation", AcknowledgedAt: acknowledgedAt, EscalatedAt: escalatedAt));
                }

                if (random.Next(2) == 0)
                {
                    Add(new NotificationSent(NewId(), (NotificationChannel)random.Next(2), "alert-raised", raisedAt.AddSeconds(5), caseId, alertId));
                }
            }

            for (var task = random.Next(0, 4); task > 0; task--)
            {
                var taskId = NewId();
                var createdAt = At(t + random.Next(0, 3_000));
                var dueAt = createdAt.AddHours(random.Next(1, 72));
                var priority = (TaskPriority)random.Next(4);
                Add(new TaskCreated(taskId, caseId, "alert-follow-up", priority, dueAt, createdAt));
                var taskStatus = CareTaskStatus.Open;
                Guid? assignee = null;
                for (var assignment = random.Next(0, 3); assignment > 0; assignment--)
                {
                    var next = Coordinators[random.Next(Coordinators.Length)];
                    Add(new TaskAssigned(taskId, caseId, next, priority, dueAt, createdAt.AddMinutes(10 * (3 - assignment)), assignee));
                    assignee = next;
                }

                if (random.Next(2) == 0)
                {
                    Add(new TaskStatusChanged(taskId, caseId, CareTaskStatus.InProgress, taskStatus, createdAt.AddMinutes(45)));
                    taskStatus = CareTaskStatus.InProgress;
                }

                switch (random.Next(3))
                {
                    case 0:
                        var completedAt = createdAt.AddHours(random.Next(1, 96));
                        Add(new TaskStatusChanged(taskId, caseId, CareTaskStatus.Completed, taskStatus, completedAt));
                        Add(new TaskCompleted(taskId, caseId, assignee ?? Coordinators[0], completedAt));
                        break;
                    case 1:
                        Add(new TaskStatusChanged(taskId, caseId, CareTaskStatus.Canceled, taskStatus, createdAt.AddHours(2)));
                        break;
                }
            }

            for (var appointment = random.Next(0, 3); appointment > 0; appointment--)
            {
                var appointmentId = NewId();
                var bookedAt = At(t + random.Next(0, 3_000));
                var scheduledAt = bookedAt.AddDays(random.Next(1, 20));
                var type = (AppointmentType)random.Next(3);
                Add(new AppointmentBooked(appointmentId, caseId, type, scheduledAt, 30, bookedAt));
                switch (random.Next(3))
                {
                    case 0:
                        Add(new AppointmentStatusChanged(appointmentId, caseId, AppointmentStatus.Completed, AppointmentStatus.Booked, scheduledAt.AddMinutes(30)));
                        Add(new AppointmentCompleted(appointmentId, caseId, type, scheduledAt.AddMinutes(30)));
                        break;
                    case 1:
                        Add(new AppointmentStatusChanged(appointmentId, caseId, AppointmentStatus.NoShow, AppointmentStatus.Booked, scheduledAt.AddMinutes(15)));
                        Add(new AppointmentMissed(appointmentId, caseId, type, scheduledAt, scheduledAt.AddMinutes(15), "no-show"));
                        break;
                }
            }
        }

        if (random.Next(2) == 0)
        {
            Add(new NotificationSent(NewId(), NotificationChannel.Email, "daily-digest", Start.AddHours(1)));
        }

        return [.. events.OrderBy(archived => archived.OccurredAt).ThenBy(archived => archived.EventId)];
    }

    /// <summary>Formats an instant as the summaries do.</summary>
    /// <param name="instant">The instant.</param>
    /// <returns>The text.</returns>
    public static string Minute(DateTimeOffset instant) => instant.UtcDateTime.ToString("yyyy-MM-dd HH:mm 'UTC'", CultureInfo.InvariantCulture);
}
