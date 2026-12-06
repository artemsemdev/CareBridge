using System.Globalization;
using CareBridge.BuildingBlocks.Fhir;
using CareBridge.Fhir.Validation;
using Coordination.Api.Features.FhirExport;
using Coordination.Api.Features.Shared;
using Coordination.Domain.CareTasks;
using Hl7.Fhir.Model;
using FhirTask = Hl7.Fhir.Model.Task;

namespace Coordination.Api.Tests.Fhir;

/// <summary>A task as an R4 <c>Task</c> (#115): every status, priority and type, each valid R4.</summary>
public sealed class TaskFhirMapperTests
{
    private static readonly Guid CaseId = Guid.Parse("0190d000-0000-7000-8000-000000900001");

    private static readonly DateTimeOffset OpenedAt = DateTimeOffset.Parse("2026-12-05T08:00:00Z", CultureInfo.InvariantCulture);

    public static TheoryData<CareTaskStatus, TaskPriority, TaskType> Tasks()
    {
        var data = new TheoryData<CareTaskStatus, TaskPriority, TaskType>();
        foreach (var status in Enum.GetValues<CareTaskStatus>())
        {
            foreach (var priority in Enum.GetValues<TaskPriority>())
            {
                data.Add(status, priority, Enum.GetValues<TaskType>()[(int)priority % Enum.GetValues<TaskType>().Length]);
            }
        }

        return data;
    }

    [Theory]
    [MemberData(nameof(Tasks))]
    public void EveryStatusPriorityAndType_IsAValidR4Task(CareTaskStatus status, TaskPriority priority, TaskType type)
    {
        var task = Task(status, priority, type);

        var resource = TaskFhirMapper.Map(task);

        R4Validator.ShouldBeValidR4(resource);
        resource.Id.ShouldBe(task.Id.ToString());
        resource.Intent.ShouldBe(FhirTask.TaskIntent.Order);
        resource.Status.ShouldBe(TaskFhirMapper.StatusOf(status));
        resource.Priority.ShouldBe(TaskFhirMapper.PriorityOf(priority));
        resource.Code!.Coding.ShouldHaveSingleItem().Code.ShouldBe(TaskTypeCodes.CodeOf(type));
        resource.Description.ShouldBe(task.Title);
        resource.For!.Identifier!.System.ShouldBe(FhirConventions.CaseSystem);
        resource.For!.Identifier!.Value.ShouldBe(CaseId.ToString());
        resource.Restriction!.Period!.EndElement!.ToDateTimeOffset(TimeSpan.Zero).ShouldBe(task.DueAt);
    }

    [Theory]
    [InlineData(CareTaskStatus.Open, FhirTask.TaskStatus.Ready)]
    [InlineData(CareTaskStatus.InProgress, FhirTask.TaskStatus.InProgress)]
    [InlineData(CareTaskStatus.Completed, FhirTask.TaskStatus.Completed)]
    [InlineData(CareTaskStatus.Deferred, FhirTask.TaskStatus.OnHold)]
    [InlineData(CareTaskStatus.Canceled, FhirTask.TaskStatus.Cancelled)]
    public void TheStatus_IsR4sTaskStatus(CareTaskStatus status, FhirTask.TaskStatus expected)
    {
        TaskFhirMapper.StatusOf(status).ShouldBe(expected);
    }

    [Theory]
    [InlineData(TaskPriority.Low, RequestPriority.Routine)]
    [InlineData(TaskPriority.Medium, RequestPriority.Urgent)]
    [InlineData(TaskPriority.High, RequestPriority.Asap)]
    [InlineData(TaskPriority.Urgent, RequestPriority.Stat)]
    public void ThePriority_IsR4sRequestPriority_InTheSameOrder(TaskPriority priority, RequestPriority expected)
    {
        TaskFhirMapper.PriorityOf(priority).ShouldBe(expected);
    }

    [Fact]
    public void AnOpenUnassignedTask_HasNoOwnerExecutionOrReason()
    {
        var resource = TaskFhirMapper.Map(Task(CareTaskStatus.Open, TaskPriority.Medium, TaskType.Manual) with
        {
            AssigneeId = null,
            AssignedAt = null,
            Description = string.Empty,
        });

        resource.Owner.ShouldBeNull();
        resource.ExecutionPeriod.ShouldBeNull();
        resource.ReasonReference.ShouldBeNull();
        resource.BasedOn.ShouldBeEmpty();
        resource.Note.ShouldBeEmpty();
        resource.BusinessStatus.ShouldBeNull();
        resource.LastModifiedElement!.ToDateTimeOffset(TimeSpan.Zero).ShouldBe(OpenedAt);
    }

    [Fact]
    public void AnOverdueAlertTask_CarriesItsOwnerAlertNoteAndOverdue()
    {
        var alertId = Guid.CreateVersion7();
        var task = Task(CareTaskStatus.InProgress, TaskPriority.Urgent, TaskType.AlertFollowUp) with { AlertId = alertId, Overdue = true };

        var resource = TaskFhirMapper.Map(task);

        R4Validator.ShouldBeValidR4(resource);
        resource.Owner!.Type.ShouldBe("Practitioner");
        resource.Owner!.Identifier!.Value.ShouldBe(task.AssigneeId);
        resource.ReasonReference!.Identifier!.System.ShouldBe(TaskFhirMapper.AlertSystem);
        resource.ReasonReference!.Identifier!.Value.ShouldBe(alertId.ToString());
        resource.BusinessStatus!.Text.ShouldBe("Overdue");
        resource.Note.ShouldHaveSingleItem().Text.ShouldBe(task.Description);
        resource.ExecutionPeriod!.StartElement!.ToDateTimeOffset(TimeSpan.Zero).ShouldBe(task.StartedAt!.Value);
    }

    [Fact]
    public void AMilestoneTask_IsBasedOnTheMilestone()
    {
        var milestoneId = Guid.CreateVersion7();

        var resource = TaskFhirMapper.Map(Task(CareTaskStatus.Completed, TaskPriority.High, TaskType.MissedMilestoneFollowUp) with { MilestoneId = milestoneId });

        R4Validator.ShouldBeValidR4(resource);
        var basedOn = resource.BasedOn.ShouldHaveSingleItem();
        basedOn.Identifier!.System.ShouldBe(TaskFhirMapper.MilestoneSystem);
        basedOn.Identifier!.Value.ShouldBe(milestoneId.ToString());
        resource.ExecutionPeriod!.EndElement!.ToDateTimeOffset(TimeSpan.Zero).ShouldBe(OpenedAt.AddHours(3));
        resource.LastModifiedElement!.ToDateTimeOffset(TimeSpan.Zero).ShouldBe(OpenedAt.AddHours(3));
    }

    private static TaskResponse Task(CareTaskStatus status, TaskPriority priority, TaskType type)
    {
        var started = status is CareTaskStatus.InProgress or CareTaskStatus.Completed ? OpenedAt.AddHours(2) : (DateTimeOffset?)null;
        return new TaskResponse(
            Guid.CreateVersion7(),
            CaseId,
            type,
            "Call the patient",
            "Confirm the follow-up appointment.",
            priority,
            status,
            null,
            null,
            "f2b1e7a4-0000-4000-8000-000000000001",
            OpenedAt.AddHours(1),
            OpenedAt.AddDays(2),
            false,
            OpenedAt,
            started,
            status == CareTaskStatus.Deferred ? OpenedAt.AddHours(2) : null,
            status == CareTaskStatus.Completed ? OpenedAt.AddHours(3) : null,
            status == CareTaskStatus.Completed ? "f2b1e7a4-0000-4000-8000-000000000001" : null,
            status == CareTaskStatus.Canceled ? OpenedAt.AddHours(2) : null,
            status == CareTaskStatus.Canceled ? "f2b1e7a4-0000-4000-8000-000000000001" : null,
            "\"1\"");
    }
}
