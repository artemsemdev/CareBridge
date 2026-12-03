using Coordination.Domain.CareTasks;
using Coordination.Domain.Common;
using Coordination.Domain.Tests.Support;

namespace Coordination.Domain.Tests.CareTasks;

/// <summary>Assigning and reassigning a task.</summary>
public sealed class AssignmentTests
{
    private static readonly DateTimeOffset Later = Synthetic.Now.AddMinutes(5);

    [Fact]
    public void Assign_AnUnassignedTask_RecordsTheAssignee()
    {
        var task = Synthetic.OpenTask();

        var assignment = task.Assign(Synthetic.Cora, Later).ShouldSucceed();

        assignment.ShouldBe(new Assignment(Synthetic.Cora, null, Changed: true));
        task.AssigneeId.ShouldBe(Synthetic.Cora);
        task.AssignedAt.ShouldBe(Later);
        task.Status.ShouldBe(CareTaskStatus.Open);
        task.DomainEvents.ShouldBe([new CareTaskAssigned(task.Id, Synthetic.Cora, null, Later)]);
    }

    [Theory]
    [InlineData(CareTaskStatus.Open)]
    [InlineData(CareTaskStatus.InProgress)]
    [InlineData(CareTaskStatus.Deferred)]
    public void Assign_ToSomeoneElse_ReassignsAndKeepsTheStatus(CareTaskStatus status)
    {
        var task = Synthetic.TaskIn(status);
        task.Assign(Synthetic.Cora, Synthetic.Now).ShouldSucceed();
        task.DequeueDomainEvents();

        var assignment = task.Assign(Synthetic.Casey, Later).ShouldSucceed();

        assignment.ShouldBe(new Assignment(Synthetic.Casey, Synthetic.Cora, Changed: true));
        task.Status.ShouldBe(status);
        task.DomainEvents.ShouldBe([new CareTaskAssigned(task.Id, Synthetic.Casey, Synthetic.Cora, Later)]);
    }

    [Fact]
    public void Assign_ToTheCurrentAssignee_ChangesNothing()
    {
        var task = Synthetic.OpenTask();
        task.Assign(Synthetic.Cora, Synthetic.Now).ShouldSucceed();
        task.DequeueDomainEvents();

        var assignment = task.Assign(Synthetic.Cora, Later).ShouldSucceed();

        assignment.Changed.ShouldBeFalse();
        task.AssignedAt.ShouldBe(Synthetic.Now);
        task.DomainEvents.ShouldBeEmpty();
    }

    [Theory]
    [InlineData(CareTaskStatus.Completed)]
    [InlineData(CareTaskStatus.Canceled)]
    public void Assign_AClosedTask_IsAnInvalidTransition(CareTaskStatus status)
    {
        var task = Synthetic.TaskIn(status);

        var error = task.Assign(Synthetic.Casey, Later).ShouldFailWith<Assignment, DomainError.InvalidTransition>();

        error.Action.ShouldBe("Assign");
        task.DomainEvents.ShouldBeEmpty();
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("two words")]
    [InlineData("tab\there")]
    [InlineData("line\nbreak")]
    public void Assign_AnInvalidSubject_FailsOnTheAssignee(string? assignee)
    {
        Synthetic.OpenTask().Assign(assignee, Later).ShouldFailOn("assigneeId");
    }

    [Fact]
    public void Assign_TheLongestSubject_Succeeds_AndOneMoreCharacterFails()
    {
        Synthetic.OpenTask().Assign(new string('s', CareTask.MaxAssigneeLength), Later).ShouldSucceed();
        Synthetic.OpenTask().Assign(new string('s', CareTask.MaxAssigneeLength + 1), Later).ShouldFailOn("assigneeId");
    }

    [Fact]
    public void Assign_ValidatesBeforeCheckingTheStatus() =>
        Synthetic.TaskIn(CareTaskStatus.Completed).Assign(string.Empty, Later).ShouldFailOn("assigneeId");
}
