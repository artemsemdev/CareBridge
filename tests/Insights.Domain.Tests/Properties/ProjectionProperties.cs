using CsCheck;
using Insights.Domain.Events;
using Insights.Domain.Projections;
using Insights.Domain.Queries;
using static Insights.Domain.Tests.Support.Synthetic;

namespace Insights.Domain.Tests.Properties;

/// <summary>
/// The projections are a function of the set of events, not of their order or their copies (CsCheck): what the live
/// consumer builds from events as the broker delivers them is what a rebuild builds from the archive.
/// </summary>
public sealed class ProjectionProperties
{
    private static readonly DateTimeOffset AsOf = Start.AddDays(4);

    /// <summary>A scenario, and a permutation of it with some events delivered more than once.</summary>
    private static readonly Gen<(IReadOnlyList<ArchivedEvent> InOrder, IReadOnlyList<ArchivedEvent> Delivered)> Deliveries =
        Gen.Select(Gen.Int[0, 100_000], Gen.Int[1, 4], Gen.Int, Gen.Int[0, 10]).Select((seed, cases, shuffle, copies) =>
        {
            var inOrder = Scenario(seed, cases);
            var random = new Random(shuffle);
            List<ArchivedEvent> delivered = [.. inOrder, .. Enumerable.Range(0, copies).Select(_ => inOrder[random.Next(inOrder.Count)])];
            random.Shuffle(System.Runtime.InteropServices.CollectionsMarshal.AsSpan(delivered));
            return ((IReadOnlyList<ArchivedEvent>)inOrder, (IReadOnlyList<ArchivedEvent>)delivered);
        });

    [Fact]
    public void AnyOrder_WithDuplicates_GivesTheSameProjections_AsTheOrderedHistory() =>
        Deliveries.Sample((inOrder, delivered) =>
        {
            var expected = Apply(inOrder);
            var actual = Apply(delivered);

            Snapshot(actual).ShouldBe(Snapshot(expected));
            actual.AppliedEvents.ShouldBe(inOrder.Count);
        });

    [Fact]
    public void AnyOrder_WithDuplicates_GivesTheSameDashboardWorkloadAndCharts() =>
        Deliveries.Sample((inOrder, delivered) =>
        {
            var expected = Apply(inOrder);
            var actual = Apply(delivered);
            var from = DateOnly.FromDateTime(Start.UtcDateTime);
            var to = from.AddDays(20);

            InsightsReadModels.Dashboard(actual, AsOf).ShouldBe(InsightsReadModels.Dashboard(expected, AsOf));
            InsightsReadModels.Workload(actual, AsOf).ShouldBe(InsightsReadModels.Workload(expected, AsOf));
            InsightsReadModels.TaskSla(actual, from, to).ShouldBe(InsightsReadModels.TaskSla(expected, from, to));
            InsightsReadModels.AlertStats(actual, from, to).ShouldBe(InsightsReadModels.AlertStats(expected, from, to));
        });

    [Fact]
    public void Merges_AreJoins_CommutativeAssociativeAndIdempotent() =>
        Gen.Int[0, 100_000].Sample(seed =>
        {
            // Every partial row an event contributes, grouped by the row it lands in: merging a group in any grouping and
            // order, and merging a part twice, gives the same row. This is what lets the live consumer project the events
            // of one row in whatever order its listeners take them and still converge.
            var changes = Scenario(seed, 2).Select(Projector.Project).ToList();
            AssertJoin(changes.Select(change => change.Case).OfType<CaseState>(), state => state.CaseId, CaseState.Merge);
            AssertJoin(changes.Select(change => change.Alert).OfType<AlertState>(), state => state.AlertId, AlertState.Merge);
            AssertJoin(changes.Select(change => change.Task).OfType<TaskState>(), state => state.TaskId, TaskState.Merge);
            AssertJoin(changes.SelectMany(change => change.Milestones), state => state.MilestoneId, MilestoneState.Merge);
            AssertJoin(changes.Select(change => change.Appointment).OfType<AppointmentState>(), state => state.AppointmentId, AppointmentState.Merge);
        });

    [Fact]
    public void AlertDayCounts_AddUp_ToTheAlertEventsOfEachDay() =>
        Gen.Int[0, 100_000].Sample(seed =>
        {
            var events = Scenario(seed, 3);
            var state = Apply(events);

            state.AlertDays.Values.Sum(day => day.Raised).ShouldBe(events.Count(archived => archived.Event is AlertRaised));
            state.AlertDays.Values.Sum(day => day.Acknowledged).ShouldBe(events.Count(archived => archived.Event is AlertAcknowledged));
            state.AlertDays.Values.Sum(day => day.Escalated).ShouldBe(events.Count(archived => archived.Event is AlertEscalated));
            state.AlertDays.Values.Sum(day => day.Resolved).ShouldBe(events.Count(archived => archived.Event is AlertResolved));
        });

    [Fact]
    public void TimelineSummaries_AreBounded_AndEveryCaseEventHasOneEntry() =>
        Gen.Int[0, 100_000].Sample(seed =>
        {
            var events = Scenario(seed, 3);
            var state = Apply(events);

            state.Timeline.Count.ShouldBe(events.Count(archived => archived.CaseId is not null));
            state.Timeline.Values.ShouldAllBe(entry => entry.Summary.Length <= TimelineEntry.MaxSummaryLength && entry.EventType.Length <= TimelineEntry.MaxEventTypeLength);
        });

    private static void AssertJoin<TState>(IEnumerable<TState> parts, Func<TState, Guid> keyOf, Func<TState, TState, TState> merge)
        where TState : class
    {
        foreach (var group in parts.GroupBy(keyOf))
        {
            var rows = group.ToList();
            var forward = rows.Aggregate(merge);
            var backward = Enumerable.Reverse(rows).Aggregate(merge);
            forward.ShouldBe(backward, "merging in reverse order");
            rows.Aggregate(forward, merge).ShouldBe(forward, "merging every part again");
            merge(forward, forward).ShouldBe(forward, "merging a row with itself");
            if (rows.Count >= 3)
            {
                merge(rows[0], merge(rows[1], rows[2])).ShouldBe(merge(merge(rows[0], rows[1]), rows[2]), "regrouping");
            }
        }
    }
}
