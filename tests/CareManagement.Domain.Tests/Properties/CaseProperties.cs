using CareManagement.Domain.Cases;
using CareManagement.Domain.Common;
using CareManagement.Domain.Tests.Cases;
using CsCheck;
using static CareManagement.Domain.Tests.Support.Synthetic;
using Transition = CareManagement.Domain.Common.Transition<CareManagement.Domain.Cases.CaseStatus>;

namespace CareManagement.Domain.Tests.Properties;

/// <summary>
/// Property-based tests (CsCheck, ADR-019 layer 2) of the case state machine: random command sequences never reach an
/// invalid state, agree with the documented transition matrix, and raise events that replay to the current status.
/// A failure prints a seed; add it as <c>seed:</c> to replay the case.
/// </summary>
public sealed class CaseProperties
{
    private const long Iterations = 1_000;

    /// <summary>One command: an action and how many hours pass before it.</summary>
    public sealed record Command(CaseAction Action, int HoursLater);

    private static readonly Gen<Command[]> Commands =
        Gen.Select(Gen.Enum<CaseAction>(), Gen.Int[0, 48], (action, hours) => new Command(action, hours)).Array[0, 25];

    [Fact]
    public void RandomCommands_NeverReachAnInvalidState_AndFollowTheMatrix() =>
        Commands.Sample(commands =>
        {
            var @case = OpenCase();
            _ = @case.DequeueDomainEvents();
            var now = Now;

            foreach (var command in commands)
            {
                now = now.AddHours(command.HoursLater);
                var before = @case.Status;
                var expected = ExpectedTarget(before, command.Action);

                var result = CaseTests.Execute(@case, command.Action, now);
                var events = @case.DequeueDomainEvents();

                if (expected is { } target)
                {
                    result.Value.ShouldBe(new Transition(before, target));
                    @case.Status.ShouldBe(target);
                    events.ShouldBe([new CaseStatusChanged(@case.Id, before, target, @case.Outcome, now)]);
                }
                else
                {
                    result.Value.ShouldBeOfType<DomainError.InvalidTransition>();
                    @case.Status.ShouldBe(before);
                    events.ShouldBeEmpty();
                }

                AssertInvariants(@case, before);
            }
        }, iter: Iterations);

    [Fact]
    public void Events_ReplayToTheCurrentStatus() =>
        Commands.Sample(commands =>
        {
            var @case = OpenCase();
            var now = Now;
            foreach (var command in commands)
            {
                now = now.AddHours(command.HoursLater);
                _ = CaseTests.Execute(@case, command.Action, now);
            }

            var events = @case.DequeueDomainEvents();

            events[0].ShouldBeOfType<CaseOpened>();
            var replayed = events.Skip(1).Cast<CaseStatusChanged>().Aggregate(CaseStatus.Open, (status, changed) =>
            {
                changed.From.ShouldBe(status);
                ExpectedTarget(changed.From, ActionBetween(changed.From, changed.To)).ShouldBe(changed.To);
                return changed.To;
            });
            replayed.ShouldBe(@case.Status);
            events.Select(domainEvent => domainEvent.OccurredAt).ShouldBeInOrder();
        }, iter: Iterations);

    private static void AssertInvariants(Case @case, CaseStatus before)
    {
        Enum.IsDefined(@case.Status).ShouldBeTrue();
        if (before is CaseStatus.Closed or CaseStatus.Readmitted)
        {
            @case.Status.ShouldBe(before, "Closed and Readmitted are terminal.");
        }

        (@case.HoldReason is not null).ShouldBe(@case.Status == CaseStatus.OnHold);
        (@case.Outcome is not null).ShouldBe(@case.Status == CaseStatus.Closed);
        (@case.EndedAt is not null).ShouldBe(@case.IsTerminal);
    }

    /// <summary>The oracle: the documented matrix from <see cref="CaseTests.AllowedTransitions"/>.</summary>
    private static CaseStatus? ExpectedTarget(CaseStatus from, CaseAction action) =>
        CaseTests.AllowedTransitions
            .Where(transition => transition.From == from && transition.Action == action)
            .Select(transition => (CaseStatus?)transition.To)
            .SingleOrDefault();

    private static CaseAction ActionBetween(CaseStatus from, CaseStatus to) =>
        CaseTests.AllowedTransitions.Single(transition => transition.From == from && transition.To == to).Action;
}
