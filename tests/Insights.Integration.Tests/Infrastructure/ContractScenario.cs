using Cm = CareManagement.Contracts;
using Co = Coordination.Contracts;
using Mo = Monitoring.Contracts;
using No = Notifications.Contracts;

namespace Insights.Integration.Tests.Infrastructure;

/// <summary>
/// Synthetic histories of the published contract events, as the other contexts put them on the wire: every consumed
/// type, several cases, generated ids, the same for the same seed.
/// </summary>
internal static class ContractScenario
{
    private static readonly Guid[] Coordinators =
    [
        Guid.Parse("6a1f2c3d-4e5f-4a6b-8c7d-9e0f1a2b3c4d"),
        Guid.Parse("7b2a3d4e-5f6a-4b7c-9d8e-0f1a2b3c4d5e"),
    ];

    /// <summary>Generates the events of several cases, each with its event id, in the order they happened.</summary>
    /// <param name="seed">The seed.</param>
    /// <param name="cases">How many cases.</param>
    /// <param name="now">The instant the histories end around.</param>
    /// <returns>The events.</returns>
    public static IReadOnlyList<(Guid EventId, object Event)> Generate(int seed, int cases, DateTimeOffset now)
    {
        var random = new Random(seed);
        var events = new List<(DateTimeOffset At, Guid EventId, object Event)>();
        Guid NewId()
        {
            Span<byte> bytes = stackalloc byte[16];
            random.NextBytes(bytes);
            return new Guid(bytes);
        }

        void Add(DateTimeOffset at, object @event) => events.Add((at, NewId(), @event));

        for (var index = 0; index < cases; index++)
        {
            var caseId = NewId();
            var opened = now.AddDays(-random.Next(1, 40)).AddMinutes(-random.Next(0, 600));
            var discharged = DateOnly.FromDateTime(opened.UtcDateTime);
            Add(opened, new Cm.CaseOpened(caseId, discharged, opened));
            Add(opened.AddHours(1), new Cm.CaseStatusChanged(caseId, Cm.CaseStatus.Active, Cm.CaseStatus.Open, opened.AddHours(1)));
            if (random.Next(4) == 0)
            {
                var at = opened.AddDays(random.Next(1, 20));
                Add(at, new Cm.CaseStatusChanged(caseId, random.Next(2) == 0 ? Cm.CaseStatus.Readmitted : Cm.CaseStatus.Closed, Cm.CaseStatus.Active, at));
            }

            var carePlanId = NewId();
            var milestones = Enumerable.Range(0, random.Next(1, 4))
                .Select(number => new Cm.PlannedMilestone(NewId(), $"milestone-{number}", Cm.MilestoneKind.PhoneCall, discharged.AddDays(random.Next(1, 30))))
                .ToList();
            Add(opened.AddHours(2), new Cm.CarePlanActivated(carePlanId, caseId, "post-discharge-chf", 1, milestones, opened.AddHours(2)));
            foreach (var milestone in milestones)
            {
                var at = opened.AddHours(random.Next(3, 400));
                switch (random.Next(4))
                {
                    case 0:
                        Add(at, new Cm.MilestoneCompleted(milestone.MilestoneId, carePlanId, caseId, milestone.MilestoneCode, Cm.MilestoneCompletionSource.Manual, at));
                        break;
                    case 1:
                        Add(at, new Cm.MilestoneSkipped(milestone.MilestoneId, carePlanId, caseId, milestone.MilestoneCode, at));
                        break;
                    case 2:
                        Add(at, new Cm.MilestoneMissed(milestone.MilestoneId, carePlanId, caseId, milestone.MilestoneCode, milestone.DueOn, at));
                        break;
                }
            }

            Add(opened.AddHours(3), new Mo.ObservationRecorded(NewId(), caseId, "59408-5", opened.AddHours(3), opened.AddHours(3)));
            for (var alert = random.Next(1, 4); alert > 0; alert--)
            {
                var alertId = NewId();
                var severity = (Mo.AlertSeverity)random.Next(4);
                var raisedAt = opened.AddHours(random.Next(3, 400));
                // A reading from a few minutes before the alert, or one that arrived days late (counted on its own day).
                var effectiveAt = random.Next(3) == 0 ? raisedAt.AddDays(-random.Next(1, 10)) : raisedAt.AddMinutes(-2);
                Add(raisedAt, new Mo.AlertRaised(
                    alertId, caseId, Mo.AlertType.Threshold, severity, raisedAt, "threshold.oxygen-saturation", 1, EffectiveAt: effectiveAt));
                if (random.Next(2) == 0)
                {
                    Add(raisedAt.AddMinutes(20), new Mo.AlertEscalated(alertId, caseId, Mo.AlertType.Threshold, severity, raisedAt, raisedAt.AddMinutes(20), "threshold.oxygen-saturation"));
                }

                if (random.Next(2) == 0)
                {
                    Add(raisedAt.AddMinutes(30), new Mo.AlertAcknowledged(alertId, caseId, Mo.AlertType.Threshold, severity, raisedAt, raisedAt.AddMinutes(30), "threshold.oxygen-saturation"));
                    Add(raisedAt.AddHours(2), new Mo.AlertResolved(alertId, caseId, Mo.AlertType.Threshold, severity, raisedAt, raisedAt.AddHours(2), "threshold.oxygen-saturation", AcknowledgedAt: raisedAt.AddMinutes(30)));
                }

                Add(raisedAt.AddSeconds(5), new No.NotificationSent(NewId(), No.NotificationChannel.InApp, "synthetic-recipient", "alert-raised", raisedAt.AddSeconds(5), caseId, alertId));

                var taskId = NewId();
                var dueAt = raisedAt.AddHours(random.Next(1, 48));
                Add(raisedAt.AddSeconds(10), new Co.TaskCreated(taskId, caseId, "alert-follow-up", Co.TaskPriority.High, dueAt, raisedAt.AddSeconds(10), alertId));
                var assignee = Coordinators[random.Next(Coordinators.Length)];
                Add(raisedAt.AddMinutes(1), new Co.TaskAssigned(taskId, caseId, assignee, Co.TaskPriority.High, dueAt, raisedAt.AddMinutes(1)));
                if (random.Next(2) == 0)
                {
                    var completedAt = raisedAt.AddHours(random.Next(1, 72));
                    Add(completedAt, new Co.TaskStatusChanged(taskId, caseId, Co.CareTaskStatus.Completed, Co.CareTaskStatus.Open, completedAt));
                    Add(completedAt, new Co.TaskCompleted(taskId, caseId, assignee, completedAt, alertId));
                }
            }

            var appointmentId = NewId();
            var scheduledAt = opened.AddDays(random.Next(1, 30));
            Add(opened.AddHours(4), new Co.AppointmentBooked(appointmentId, caseId, Co.AppointmentType.FollowUp, scheduledAt, 30, opened.AddHours(4)));
            switch (random.Next(3))
            {
                case 0:
                    Add(scheduledAt.AddMinutes(30), new Co.AppointmentStatusChanged(appointmentId, caseId, Co.AppointmentStatus.Completed, Co.AppointmentStatus.Booked, scheduledAt.AddMinutes(30)));
                    Add(scheduledAt.AddMinutes(30), new Co.AppointmentCompleted(appointmentId, caseId, Co.AppointmentType.FollowUp, scheduledAt.AddMinutes(30)));
                    break;
                case 1:
                    Add(scheduledAt.AddMinutes(15), new Co.AppointmentStatusChanged(appointmentId, caseId, Co.AppointmentStatus.NoShow, Co.AppointmentStatus.Booked, scheduledAt.AddMinutes(15)));
                    Add(scheduledAt.AddMinutes(15), new Co.AppointmentMissed(appointmentId, caseId, Co.AppointmentType.FollowUp, scheduledAt, scheduledAt.AddMinutes(15), "no-show"));
                    break;
            }
        }

        return [.. events.OrderBy(entry => entry.At).ThenBy(entry => entry.EventId).Select(entry => (entry.EventId, entry.Event))];
    }
}
