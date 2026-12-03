using Coordination.Domain.CareTasks;
using Coordination.Domain.Common;
using Coordination.Domain.Tests.Support;
using CsCheck;

namespace Coordination.Domain.Tests.Properties;

/// <summary>
/// Property-based tests (CsCheck, ADR-019 layer 2) of the task: any sequence of lifecycle actions and assignments by any
/// of three users follows the state machine and the two narrowing rules, records exactly the events it allows, and never
/// leaves a closed task; any alert gets the priority of its severity and a due date its SLA after it was raised; and any
/// valid SLA policy orders the due dates by priority. A failure prints a seed; add it as <c>seed:</c> to replay the case.
/// </summary>
public sealed class CareTaskProperties
{
    private const long Iterations = 1_000;

    private static readonly string[] Users = [Synthetic.Cora, Synthetic.Casey, "synthetic-persona-omar"];

    /// <summary>A step: an action (or, as <see langword="null"/>, an assignment), the user, and the minutes since the last step.</summary>
    private static readonly Gen<(CareTaskAction? Action, int User, int Minutes)> Steps =
        Gen.Select(Gen.Enum<CareTaskAction>().Nullable(0.2), Gen.Int[0, Users.Length - 1], Gen.Int[0, 90]);

    [Fact]
    public void AnySequence_FollowsTheStateMachineAndTheNarrowingRules() =>
        Steps.Array[0, 12].Sample(
            steps =>
            {
                var task = Synthetic.OpenTask();
                var status = CareTaskStatus.Open;
                string? assignee = null;
                var now = Synthetic.Now;

                foreach (var (action, user, minutes) in steps)
                {
                    now = now.AddMinutes(minutes);
                    var actor = Users[user];
                    var closed = status is CareTaskStatus.Completed or CareTaskStatus.Canceled;
                    if (action is not { } move)
                    {
                        var assigned = task.Assign(actor, now);
                        (assigned.Error is DomainError.InvalidTransition).ShouldBe(closed);
                        if (!closed)
                        {
                            assigned.Value.ShouldBeOfType<Assignment>().Changed.ShouldBe(assignee != actor);
                            assignee = actor;
                        }

                        task.DomainEvents.Count.ShouldBe(!closed && assigned.Value is Assignment { Changed: true } ? 1 : 0);
                    }
                    else
                    {
                        var target = CareTask.TargetStatus(status, move);
                        var narrowed = target is not null
                            && ((move == CareTaskAction.Start && assignee is not null && assignee != actor)
                                || (move == CareTaskAction.Complete && assignee != actor));
                        var result = task.Apply(move, actor, now);

                        switch (result.Error)
                        {
                            case null:
                                target.ShouldNotBeNull();
                                narrowed.ShouldBeFalse();
                                var takesIt = move == CareTaskAction.Start && assignee is null;
                                task.DomainEvents.Count.ShouldBe(takesIt ? 2 : 1);
                                assignee = takesIt ? actor : assignee;
                                status = target.Value;
                                break;
                            case DomainError.InvalidTransition:
                                target.ShouldBeNull();
                                task.DomainEvents.ShouldBeEmpty();
                                break;
                            case DomainError.NotPermitted:
                                narrowed.ShouldBeTrue();
                                task.DomainEvents.ShouldBeEmpty();
                                break;
                            default:
                                throw new ShouldAssertException($"Unexpected {result.Error}.");
                        }
                    }

                    task.DequeueDomainEvents();
                    task.Status.ShouldBe(status);
                    task.AssigneeId.ShouldBe(assignee);
                    (task.CompletedBy is not null).ShouldBe(status == CareTaskStatus.Completed);
                    (task.CanceledBy is not null).ShouldBe(status == CareTaskStatus.Canceled);
                    task.IsClosed.ShouldBe(status is CareTaskStatus.Completed or CareTaskStatus.Canceled);
                }
            },
            iter: Iterations);

    [Fact]
    public void AnyAlert_GetsThePriorityOfItsSeverity_DueItsSlaAfterItWasRaised() =>
        Gen.Select(Gen.Enum<AlertKind>(), Gen.Enum<AlertSeverity>(), Gen.Int[-10_000, 0], Gen.String[0, 300]).Sample(
            (kind, severity, minutes, rule) =>
            {
                var raisedAt = Synthetic.Now.AddMinutes(minutes);
                var alert = new SourceAlert(Synthetic.AlertId, Synthetic.CaseId, kind, severity, raisedAt, rule, Synthetic.MilestoneId);

                var task = CareTask.CreateFromAlert(alert, TaskSlaPolicy.Default, Synthetic.Now).ShouldSucceed();

                task.Priority.ShouldBe(AlertTaskPolicy.PriorityFor(severity));
                ((int)task.Priority).ShouldBe((int)severity, "the priority ranks like the severity");
                task.DueAt.ShouldBe(raisedAt + TaskSlaPolicy.Default.For(task.Priority));
                task.Title.Length.ShouldBeInRange(1, CareTask.MaxTitleLength);
                (task.MilestoneId is not null).ShouldBe(kind == AlertKind.MissedMilestone);
            },
            iter: Iterations);

    [Fact]
    public void AnyValidSla_DueDatesFollowThePriority() =>
        Gen.Int[1, 10_000].Array[4].Sample(
            minutes =>
            {
                var sorted = minutes.Order().Select(value => TimeSpan.FromMinutes(value)).ToArray();
                var sla = new TaskSlaPolicy(sorted[0], sorted[1], sorted[2], sorted[3]);

                sla.IsValid.ShouldBeTrue();
                sla.DueAt(TaskPriority.Urgent, Synthetic.Now).ShouldBeLessThanOrEqualTo(sla.DueAt(TaskPriority.High, Synthetic.Now));
                sla.DueAt(TaskPriority.High, Synthetic.Now).ShouldBeLessThanOrEqualTo(sla.DueAt(TaskPriority.Medium, Synthetic.Now));
                sla.DueAt(TaskPriority.Medium, Synthetic.Now).ShouldBeLessThanOrEqualTo(sla.DueAt(TaskPriority.Low, Synthetic.Now));
            },
            iter: Iterations);

    [Fact]
    public void AnyManualDueDate_IsAcceptedExactlyWithinAYearAhead() =>
        Gen.Int[-600, (int)CareTask.MaxDueAhead.TotalMinutes + 600].Sample(
            minutes =>
            {
                var due = Synthetic.Now.AddMinutes(minutes);
                var result = CareTask.CreateManual(Synthetic.CaseId, "Call", null, TaskPriority.Low, due, TaskSlaPolicy.Default, Synthetic.Now);

                result.IsSuccess.ShouldBe(minutes > 0 && due <= Synthetic.Now + CareTask.MaxDueAhead);
            },
            iter: Iterations);
}
