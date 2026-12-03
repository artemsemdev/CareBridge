using Coordination.Domain.CareTasks;
using Coordination.Domain.Common;
using Coordination.Domain.Tests.Support;

namespace Coordination.Domain.Tests.CareTasks;

/// <summary>The task lifecycle: every move the state machine allows, the ones it refuses, and the two narrowing rules.</summary>
public sealed class CareTaskLifecycleTests
{
    private static readonly DateTimeOffset Later = Synthetic.Now.AddMinutes(30);

    public static TheoryData<CareTaskStatus, CareTaskAction, CareTaskStatus> AllowedMoves => new()
    {
        { CareTaskStatus.Open, CareTaskAction.Start, CareTaskStatus.InProgress },
        { CareTaskStatus.Open, CareTaskAction.Defer, CareTaskStatus.Deferred },
        { CareTaskStatus.Open, CareTaskAction.Cancel, CareTaskStatus.Canceled },
        { CareTaskStatus.InProgress, CareTaskAction.Complete, CareTaskStatus.Completed },
        { CareTaskStatus.InProgress, CareTaskAction.Defer, CareTaskStatus.Deferred },
        { CareTaskStatus.InProgress, CareTaskAction.Reopen, CareTaskStatus.Open },
        { CareTaskStatus.InProgress, CareTaskAction.Cancel, CareTaskStatus.Canceled },
        { CareTaskStatus.Deferred, CareTaskAction.Reopen, CareTaskStatus.Open },
        { CareTaskStatus.Deferred, CareTaskAction.Cancel, CareTaskStatus.Canceled },
    };

    public static TheoryData<CareTaskStatus, CareTaskAction> RefusedMoves
    {
        get
        {
            var allowed = AllowedMoves.Select(row => (row.Data.Item1, row.Data.Item2)).ToHashSet();
            var refused = new TheoryData<CareTaskStatus, CareTaskAction>();
            foreach (var status in Enum.GetValues<CareTaskStatus>())
            {
                foreach (var action in Enum.GetValues<CareTaskAction>().Where(action => !allowed.Contains((status, action))))
                {
                    refused.Add(status, action);
                }
            }

            return refused;
        }
    }

    [Theory]
    [MemberData(nameof(AllowedMoves))]
    public void Apply_AnAllowedMove_ChangesTheStatusAndRecordsIt(CareTaskStatus from, CareTaskAction action, CareTaskStatus to)
    {
        var task = Synthetic.TaskIn(from);

        var transition = task.Apply(action, Synthetic.Cora, Later).ShouldSucceed();

        transition.ShouldBe(new Transition<CareTaskStatus>(from, to));
        task.Status.ShouldBe(to);
        task.DomainEvents.OfType<CareTaskStatusChanged>().Single().ShouldBe(new CareTaskStatusChanged(task.Id, from, to, Later));
        CareTask.TargetStatus(from, action).ShouldBe(to);
    }

    [Theory]
    [MemberData(nameof(RefusedMoves))]
    public void Apply_ARefusedMove_IsAnInvalidTransition_AndChangesNothing(CareTaskStatus from, CareTaskAction action)
    {
        var task = Synthetic.TaskIn(from);

        var error = task.Apply(action, Synthetic.Cora, Later).ShouldFailWith<Transition<CareTaskStatus>, DomainError.InvalidTransition>();

        error.ShouldBe(new DomainError.InvalidTransition("Task", task.Id, from.ToString(), action.ToString()));
        task.Status.ShouldBe(from);
        task.DomainEvents.ShouldBeEmpty();
        CareTask.TargetStatus(from, action).ShouldBeNull();
    }

    [Fact]
    public void Start_AnUnassignedTask_AssignsItToTheActor()
    {
        var task = Synthetic.OpenTask();

        task.Start(Synthetic.Cora, Later).ShouldSucceed();

        task.AssigneeId.ShouldBe(Synthetic.Cora);
        task.AssignedAt.ShouldBe(Later);
        task.StartedAt.ShouldBe(Later);
        task.DomainEvents.ShouldBe(
        [
            new CareTaskAssigned(task.Id, Synthetic.Cora, null, Later),
            new CareTaskStatusChanged(task.Id, CareTaskStatus.Open, CareTaskStatus.InProgress, Later),
        ]);
    }

    [Fact]
    public void Start_ATaskAssignedToTheActor_KeepsTheAssignment()
    {
        var task = Synthetic.OpenTask();
        task.Assign(Synthetic.Cora, Synthetic.Now).ShouldSucceed();
        task.DequeueDomainEvents();

        task.Start(Synthetic.Cora, Later).ShouldSucceed();

        task.AssignedAt.ShouldBe(Synthetic.Now);
        task.DomainEvents.ShouldHaveSingleItem().ShouldBeOfType<CareTaskStatusChanged>();
    }

    [Fact]
    public void Start_ATaskAssignedToSomeoneElse_IsNotPermitted()
    {
        var task = Synthetic.OpenTask();
        task.Assign(Synthetic.Casey, Synthetic.Now).ShouldSucceed();
        task.DequeueDomainEvents();

        var error = task.Start(Synthetic.Cora, Later).ShouldFailWith<Transition<CareTaskStatus>, DomainError.NotPermitted>();

        error.Rule.ShouldBe("task.assigned-to-another");
        task.Status.ShouldBe(CareTaskStatus.Open);
        task.AssigneeId.ShouldBe(Synthetic.Casey);
        task.DomainEvents.ShouldBeEmpty();
    }

    [Fact]
    public void Start_ADeferredTaskAssignedToSomeoneElse_IsAnInvalidTransitionFirst()
    {
        var task = Synthetic.TaskIn(CareTaskStatus.Deferred);

        task.Start(Synthetic.Casey, Later).ShouldFailWith<Transition<CareTaskStatus>, DomainError.InvalidTransition>();
    }

    [Fact]
    public void Complete_ByTheAssignee_RecordsWhoAndWhen()
    {
        var task = Synthetic.TaskIn(CareTaskStatus.InProgress);

        task.Complete(Synthetic.Cora, Later).ShouldSucceed();

        task.CompletedAt.ShouldBe(Later);
        task.CompletedBy.ShouldBe(Synthetic.Cora);
        task.IsClosed.ShouldBeTrue();
    }

    [Fact]
    public void Complete_BySomeoneElse_IsNotPermitted()
    {
        var task = Synthetic.TaskIn(CareTaskStatus.InProgress);

        var error = task.Complete(Synthetic.Casey, Later).ShouldFailWith<Transition<CareTaskStatus>, DomainError.NotPermitted>();

        error.Rule.ShouldBe("task.only-assignee-completes");
        task.Status.ShouldBe(CareTaskStatus.InProgress);
        task.CompletedBy.ShouldBeNull();
    }

    [Fact]
    public void Complete_AfterReassignment_IsTheNewAssignees()
    {
        var task = Synthetic.TaskIn(CareTaskStatus.InProgress);
        task.Assign(Synthetic.Casey, Later).ShouldSucceed();

        task.Complete(Synthetic.Cora, Later).ShouldFailWith<Transition<CareTaskStatus>, DomainError.NotPermitted>();
        task.Complete(Synthetic.Casey, Later).ShouldSucceed();

        task.CompletedBy.ShouldBe(Synthetic.Casey);
    }

    [Fact]
    public void Defer_KeepsTheAssigneeAndRecordsWhen()
    {
        var task = Synthetic.TaskIn(CareTaskStatus.InProgress);

        task.Defer(Synthetic.Cora, Later).ShouldSucceed();

        task.AssigneeId.ShouldBe(Synthetic.Cora);
        task.DeferredAt.ShouldBe(Later);
    }

    [Fact]
    public void Cancel_RecordsWhoAndWhen()
    {
        var task = Synthetic.TaskIn(CareTaskStatus.Deferred);

        task.Cancel(Synthetic.Casey, Later).ShouldSucceed();

        task.CanceledAt.ShouldBe(Later);
        task.CanceledBy.ShouldBe(Synthetic.Casey);
        task.IsClosed.ShouldBeTrue();
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData(" ")]
    public void Apply_WithoutAnActor_Throws(string? actor)
    {
        var task = Synthetic.OpenTask();

        foreach (var action in Enum.GetValues<CareTaskAction>())
        {
            Should.Throw<ArgumentException>(() => task.Apply(action, actor!, Later));
        }
    }

    [Fact]
    public void Apply_AnUndefinedAction_Throws() =>
        Should.Throw<ArgumentOutOfRangeException>(() => Synthetic.OpenTask().Apply((CareTaskAction)99, Synthetic.Cora, Later));

    [Theory]
    [InlineData(CareTaskStatus.Open, true)]
    [InlineData(CareTaskStatus.InProgress, true)]
    [InlineData(CareTaskStatus.Deferred, true)]
    [InlineData(CareTaskStatus.Completed, false)]
    [InlineData(CareTaskStatus.Canceled, false)]
    public void IsOverdue_IsTrueForATaskThatIsNotClosed_PastItsDueDate(CareTaskStatus status, bool overdueWhenPastDue)
    {
        var task = Synthetic.TaskIn(status);

        task.IsOverdue(task.DueAt).ShouldBeFalse("due now is not overdue yet");
        task.IsOverdue(task.DueAt.AddTicks(1)).ShouldBe(overdueWhenPastDue);
    }
}
