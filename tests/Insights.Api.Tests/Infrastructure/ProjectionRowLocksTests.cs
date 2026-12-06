using Insights.Api.Infrastructure.Projections;
using Insights.Domain.Events;
using Insights.Domain.Projections;
using Cm = CareManagement.Contracts;
using Co = Coordination.Contracts;
using Mo = Monitoring.Contracts;
using StateTable = Insights.Api.Infrastructure.Projections.ProjectionRowLocks.StateTable;

namespace Insights.Api.Tests.Infrastructure;

/// <summary>
/// The lock keys of the projection state rows (#318): one per row an event changes, distinct, in the order they are
/// taken, and the same for the same row in every process.
/// </summary>
public sealed class ProjectionRowLocksTests
{
    private static readonly DateTimeOffset Now = new(2026, 12, 6, 9, 0, 0, TimeSpan.Zero);

    [Fact]
    public void CaseEvents_LockTheCaseRow_TheSameKeyForBoth()
    {
        var caseId = Guid.CreateVersion7();

        var opened = ProjectionRowLocks.KeysOf(Changes(new Cm.CaseOpened(caseId, DateOnly.FromDateTime(Now.UtcDateTime), Now)));
        var activated = ProjectionRowLocks.KeysOf(Changes(new Cm.CaseStatusChanged(caseId, Cm.CaseStatus.Active, Cm.CaseStatus.Open, Now)));

        opened.ShouldBe([ProjectionRowLocks.Key(StateTable.Case, caseId)]);
        activated.ShouldBe(opened);
    }

    [Fact]
    public void ActivatedCarePlan_LocksEachMilestoneRow_InAscendingOrder()
    {
        var milestones = Enumerable.Range(0, 5)
            .Select(index => new Cm.PlannedMilestone(Guid.NewGuid(), $"milestone-{index}", Cm.MilestoneKind.PhoneCall, DateOnly.FromDateTime(Now.UtcDateTime)))
            .ToList();
        var activated = new Cm.CarePlanActivated(Guid.CreateVersion7(), Guid.CreateVersion7(), "general", 1, milestones, Now);

        var keys = ProjectionRowLocks.KeysOf(Changes(activated));

        keys.Count.ShouldBe(milestones.Count);
        keys.ShouldBe([.. keys.Order()], "ascending, so two writers never wait for each other in a cycle");
        keys.ShouldBe(
            [.. milestones.Select(milestone => ProjectionRowLocks.Key(StateTable.Milestone, milestone.MilestoneId))],
            ignoreOrder: true);
    }

    [Fact]
    public void EventsWithoutAStateRow_LockNothing()
    {
        var recorded = new Mo.ObservationRecorded(Guid.CreateVersion7(), Guid.CreateVersion7(), "59408-5", Now, Now);

        ProjectionRowLocks.KeysOf(Changes(recorded)).ShouldBeEmpty();
    }

    [Fact]
    public void TheSameId_InDifferentTables_GivesDifferentKeys()
    {
        var id = Guid.CreateVersion7();

        var keys = Enum.GetValues<StateTable>().Select(table => ProjectionRowLocks.Key(table, id)).ToList();

        keys.Distinct().Count().ShouldBe(keys.Count);
        ProjectionRowLocks.KeysOf(Changes(new Co.TaskAssigned(id, Guid.CreateVersion7(), Guid.CreateVersion7(), Co.TaskPriority.High, Now, Now)))
            .ShouldBe([ProjectionRowLocks.Key(StateTable.Task, id)]);
    }

    [Fact]
    public void Key_IsFixed_SoEveryVersionOfTheConsumerTakesTheSameLock()
    {
        // The id's 16 bytes, read as four little-endian 32-bit words and folded with XOR: 1 ^ 0x00030002 ^ 4 ^ 0x05000000.
        var id = Guid.Parse("00000001-0002-0003-0400-000000000005");

        ProjectionRowLocks.Key(StateTable.Case, id).ShouldBe((1, 0x05030007));
        ProjectionRowLocks.Key(StateTable.Appointment, id).ShouldBe((5, 0x05030007));
    }

    private static ProjectionChanges Changes(object integrationEvent) =>
        Projector.Project(new ArchivedEvent(Guid.CreateVersion7(), ContractMapper.ToDomain(integrationEvent)));
}
