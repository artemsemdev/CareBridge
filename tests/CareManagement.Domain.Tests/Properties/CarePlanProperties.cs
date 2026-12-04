using CareManagement.Domain.CarePlans;
using CareManagement.Domain.Common;
using CareManagement.Domain.Tests.Support;
using CsCheck;
using static CareManagement.Domain.Tests.Support.Synthetic;

namespace CareManagement.Domain.Tests.Properties;

/// <summary>
/// Property-based tests (CsCheck, ADR-019 layer 2) of the care plan and milestone state machines: random command
/// sequences never reach an invalid state, a resolved milestone is left only by a late completion from a task (#79), an
/// active plan is Completed exactly when all its milestones are terminal, and the events raised replay to the current
/// state. A failure prints a seed; add it as <c>seed:</c> to replay it.
/// </summary>
public sealed class CarePlanProperties
{
    private const long Iterations = 1_000;

    /// <summary>The plan commands the generator picks from.</summary>
    public enum PlanCommand
    {
        Activate,
        Cancel,
        MarkMilestoneDue,
        CompleteMilestone,
        SkipMilestone,
        MarkMilestoneMissed,
    }

    /// <summary>
    /// One command: what to do, which milestone (an index past the last milestone names an unknown one), whether the
    /// completion comes from a task, and how many hours pass before it.
    /// </summary>
    public sealed record Command(PlanCommand Kind, int MilestoneIndex, bool FromTask, int HoursLater);

    /// <summary>A plan's milestone count and a command sequence. Milestones fall due 2, 7, 14, 21 and 28 days after discharge.</summary>
    public sealed record Scenario(int MilestoneCount, Command[] Commands);

    private static readonly Gen<Command> CommandGen = Gen.Select(
        Gen.Frequency(
            (2, Gen.Const(PlanCommand.Activate)),
            (1, Gen.Const(PlanCommand.Cancel)),
            (4, Gen.Const(PlanCommand.MarkMilestoneDue)),
            (4, Gen.Const(PlanCommand.CompleteMilestone)),
            (2, Gen.Const(PlanCommand.SkipMilestone)),
            (3, Gen.Const(PlanCommand.MarkMilestoneMissed))),
        Gen.Int[0, 5],
        Gen.Bool,
        Gen.Int[0, 96],
        (kind, index, fromTask, hours) => new Command(kind, index, fromTask, hours));

    private static readonly Gen<Scenario> Scenarios =
        Gen.Select(Gen.Int[0, 5], CommandGen.Array[0, 40], (count, commands) => new Scenario(count, commands));

    [Fact]
    public void RandomCommands_NeverReachAnInvalidState()
    {
        Scenarios.Sample(scenario =>
        {
            var plan = DraftPlan(scenario.MilestoneCount);
            _ = plan.DequeueDomainEvents();
            var now = Now;

            foreach (var command in scenario.Commands)
            {
                now = now.AddHours(command.HoursLater);
                var before = Snapshot.Of(plan);

                var outcome = Execute(plan, command, now);
                var events = plan.DequeueDomainEvents();
                var after = Snapshot.Of(plan);

                AssertValid(plan);
                AssertResolvedStatesAreLeftOnlyByALateCompletion(before, after, command, outcome);
                if (outcome is DomainError or AlreadyCompleted)
                {
                    after.ShouldBe(before, $"{command} returned {outcome} but changed the plan.");
                    events.ShouldBeEmpty();
                }
                else
                {
                    after.ShouldNotBe(before, $"{command} succeeded but changed nothing.");
                }
            }
        }, iter: Iterations);
    }

    [Fact]
    public void ActivePlan_IsCompleted_IfAndOnlyIfAllMilestonesAreTerminal()
    {
        Scenarios.Sample(scenario =>
        {
            var plan = DraftPlan(scenario.MilestoneCount);
            var now = Now;

            foreach (var command in scenario.Commands)
            {
                now = now.AddHours(command.HoursLater);
                _ = Execute(plan, command, now);

                var allTerminal = plan.Milestones.All(milestone => milestone.IsTerminal);
                if (plan.Status is CarePlanStatus.Active or CarePlanStatus.Completed)
                {
                    (plan.Status == CarePlanStatus.Completed).ShouldBe(allTerminal);
                }

                if (plan.Status == CarePlanStatus.Completed)
                {
                    plan.ActivatedAt.ShouldNotBeNull();
                    plan.Milestones.ShouldNotBeEmpty();
                }
            }
        }, iter: Iterations);
    }

    [Fact]
    public void Events_AreConsistentWithStateChanges_AndReplayToTheCurrentState()
    {
        Scenarios.Sample(scenario =>
        {
            var plan = DraftPlan(scenario.MilestoneCount);
            var replay = new Replay(plan);
            replay.Apply(plan.DequeueDomainEvents());
            var now = Now;

            foreach (var command in scenario.Commands)
            {
                now = now.AddHours(command.HoursLater);
                var before = Snapshot.Of(plan);

                _ = Execute(plan, command, now);
                var events = plan.DequeueDomainEvents();

                events.ShouldAllBe(domainEvent => domainEvent.OccurredAt == now);
                var completedNow = before.Status == CarePlanStatus.Active && plan.Status == CarePlanStatus.Completed;
                events.OfType<CarePlanCompleted>().Count().ShouldBe(completedNow ? 1 : 0);
                replay.Apply(events);
                replay.State.ShouldBe(Snapshot.Of(plan), $"Replaying the events of {command} does not give the plan's state.");
            }
        }, iter: Iterations);
    }

    [Fact]
    public void MissedMilestone_IsCompletedLateByATask_UnlessThePlanWasCanceled_AndNeverByACoordinator()
    {
        Scenarios.Sample(scenario =>
        {
            var plan = DraftPlan(scenario.MilestoneCount);
            var now = Now;
            foreach (var command in scenario.Commands)
            {
                now = now.AddHours(command.HoursLater);
                _ = Execute(plan, command, now);
            }

            _ = plan.DequeueDomainEvents();
            var planStatus = plan.Status;
            foreach (var missed in plan.Milestones.Where(milestone => milestone.Status == MilestoneStatus.Missed).ToList())
            {
                plan.CompleteMilestone(missed.Id, MilestoneSource.Manual, now).ShouldFailWith<DomainError.InvalidTransition>();
                var task = (MilestoneSource)MilestoneSource.FromTask(Guid.CreateVersion7(now)).Value!;

                var outcome = plan.CompleteMilestone(missed.Id, task, now);

                if (planStatus == CarePlanStatus.Canceled)
                {
                    outcome.ShouldFailWith<DomainError.InvalidTransition>();
                    missed.Status.ShouldBe(MilestoneStatus.Missed);
                    continue;
                }

                outcome.ShouldBeCase<CompletionRecorded>().Transition.From.ShouldBe(MilestoneStatus.Missed);
                (missed.Status, missed.CompletedBy, missed.ResolvedAt).ShouldBe((MilestoneStatus.Completed, task, (DateTimeOffset?)now));
                plan.Status.ShouldBe(planStatus, "a late completion moves a resolved milestone to another resolved status");
                plan.CompleteMilestone(missed.Id, task, now.AddHours(1)).ShouldBeCase<AlreadyCompleted>();
            }

            plan.DequeueDomainEvents().OfType<CarePlanCompleted>().ShouldBeEmpty();
        }, iter: Iterations);
    }

    private static object Execute(CarePlan plan, Command command, DateTimeOffset now)
    {
        var milestoneId = command.MilestoneIndex < plan.Milestones.Count
            ? plan.Milestones[command.MilestoneIndex].Id
            : Guid.CreateVersion7(now);
        var source = command.FromTask
            ? (MilestoneSource)MilestoneSource.FromTask(Guid.CreateVersion7(now)).Value!
            : MilestoneSource.Manual;

        return command.Kind switch
        {
            PlanCommand.Activate => plan.Activate(now).Value!,
            PlanCommand.Cancel => plan.Cancel(AReason(), now).Value!,
            PlanCommand.MarkMilestoneDue => plan.MarkMilestoneDue(milestoneId, now).Value!,
            PlanCommand.CompleteMilestone => plan.CompleteMilestone(milestoneId, source, now).Value!,
            PlanCommand.SkipMilestone => plan.SkipMilestone(milestoneId, AReason(), now).Value!,
            PlanCommand.MarkMilestoneMissed => plan.MarkMilestoneMissed(milestoneId, now).Value!,
            _ => throw new ArgumentOutOfRangeException(nameof(command), command, null),
        };
    }

    private static void AssertValid(CarePlan plan)
    {
        Enum.IsDefined(plan.Status).ShouldBeTrue();
        plan.Milestones.ShouldAllBe(milestone => Enum.IsDefined(milestone.Status));
        (plan.EndedAt is not null).ShouldBe(plan.IsTerminal);
        (plan.CancellationReason is not null).ShouldBe(plan.Status == CarePlanStatus.Canceled);
        if (plan.Status == CarePlanStatus.Draft)
        {
            plan.Milestones.ShouldAllBe(milestone => milestone.Status == MilestoneStatus.Pending, "Milestones do not move in a draft.");
        }

        foreach (var milestone in plan.Milestones)
        {
            (milestone.ResolvedAt is not null).ShouldBe(milestone.IsTerminal);
            (milestone.CompletedBy is not null).ShouldBe(milestone.Status == MilestoneStatus.Completed);
            (milestone.SkipReason is not null).ShouldBe(milestone.Status == MilestoneStatus.Skipped);
            if (milestone.Status is MilestoneStatus.Due or MilestoneStatus.Missed)
            {
                milestone.BecameDueAt.ShouldNotBeNull();
            }

            if (milestone.Status == MilestoneStatus.Pending)
            {
                milestone.BecameDueAt.ShouldBeNull();
            }
        }
    }

    /// <summary>
    /// A completed or canceled plan keeps its status. A resolved milestone keeps its status too, except for a late
    /// completion (#79): Missed → Completed, only by a task, never by a coordinator, and never in a canceled plan.
    /// </summary>
    private static void AssertResolvedStatesAreLeftOnlyByALateCompletion(Snapshot before, Snapshot after, Command command, object outcome)
    {
        if (before.Status is CarePlanStatus.Completed or CarePlanStatus.Canceled)
        {
            after.Status.ShouldBe(before.Status);
        }

        for (var index = 0; index < before.Milestones.Length; index++)
        {
            if (!Milestone.IsTerminalStatus(before.Milestones[index]) || after.Milestones[index] == before.Milestones[index])
            {
                continue;
            }

            (before.Milestones[index], after.Milestones[index]).ShouldBe((MilestoneStatus.Missed, MilestoneStatus.Completed), $"{command} left a resolved milestone.");
            (command.Kind, command.FromTask, command.MilestoneIndex).ShouldBe((PlanCommand.CompleteMilestone, true, index));
            before.Status.ShouldBeOneOf(CarePlanStatus.Active, CarePlanStatus.Completed);
            outcome.ShouldBeOfType<CompletionRecorded>().Transition.From.ShouldBe(MilestoneStatus.Missed);
        }
    }

    /// <summary>The observable state of a plan: its status and its milestones' statuses.</summary>
    private sealed record Snapshot(CarePlanStatus Status, MilestoneStatus[] Milestones)
    {
        public static Snapshot Of(CarePlan plan) => new(plan.Status, [.. plan.Milestones.Select(milestone => milestone.Status)]);

        public bool Equals(Snapshot? other) =>
            other is not null && Status == other.Status && Milestones.SequenceEqual(other.Milestones);

        public override int GetHashCode() => HashCode.Combine(Status, Milestones.Length);

        public override string ToString() => $"{Status} [{string.Join(", ", Milestones)}]";
    }

    /// <summary>Rebuilds a plan's state from its domain events alone, checking each event's "from" status on the way.</summary>
    private sealed class Replay(CarePlan plan)
    {
        private readonly Dictionary<Guid, int> _indexes = plan.Milestones
            .Select((milestone, index) => (milestone.Id, index))
            .ToDictionary(pair => pair.Id, pair => pair.index);

        public Snapshot State { get; private set; } = new(CarePlanStatus.Draft, [.. plan.Milestones.Select(_ => MilestoneStatus.Pending)]);

        public void Apply(IEnumerable<IDomainEvent> events)
        {
            foreach (var domainEvent in events)
            {
                State = domainEvent switch
                {
                    CarePlanDrafted => State,
                    CarePlanActivated => Move(CarePlanStatus.Draft, CarePlanStatus.Active),
                    CarePlanCanceled canceled => Move(canceled.From, CarePlanStatus.Canceled),
                    CarePlanCompleted => Move(CarePlanStatus.Active, CarePlanStatus.Completed),
                    MilestoneBecameDue due => MoveMilestone(due.MilestoneId, MilestoneStatus.Pending, MilestoneStatus.Due),
                    MilestoneCompleted completed => MoveMilestone(completed.MilestoneId, completed.From, MilestoneStatus.Completed),
                    MilestoneSkipped skipped => MoveMilestone(skipped.MilestoneId, skipped.From, MilestoneStatus.Skipped),
                    MilestoneMissed missed => MoveMilestone(missed.MilestoneId, MilestoneStatus.Due, MilestoneStatus.Missed),
                    _ => throw new InvalidOperationException($"Unexpected event {domainEvent}."),
                };
            }
        }

        private Snapshot Move(CarePlanStatus from, CarePlanStatus to)
        {
            State.Status.ShouldBe(from);
            return State with { Status = to };
        }

        private Snapshot MoveMilestone(Guid milestoneId, MilestoneStatus from, MilestoneStatus to)
        {
            if (from == MilestoneStatus.Missed)
            {
                // A late completion (#79) also reaches a plan that completed when the milestone was missed.
                State.Status.ShouldBeOneOf(CarePlanStatus.Active, CarePlanStatus.Completed);
            }
            else
            {
                State.Status.ShouldBe(CarePlanStatus.Active, "Milestones move only while the plan is active.");
            }

            var index = _indexes[milestoneId];
            State.Milestones[index].ShouldBe(from);
            MilestoneStatus[] milestones = [.. State.Milestones];
            milestones[index] = to;
            return State with { Milestones = milestones };
        }
    }
}
