using System.Diagnostics;
using CareBridge.BuildingBlocks.Fhir;
using Coordination.Api.Features.Shared;
using Coordination.Domain.CareTasks;
using Hl7.Fhir.Model;
using FhirTask = Hl7.Fhir.Model.Task;

namespace Coordination.Api.Features.FhirExport;

/// <summary>
/// Maps a task, as the REST API represents it (<see cref="TaskResponse"/>), to an R4 <c>Task</c> (#115). The mapping,
/// element by element, is in the context README ("FHIR export"). <c>for</c> is the patient of the case
/// (<see cref="FhirReferences.PatientOfCase"/>): coordination knows a task's case, never its patient.
/// </summary>
internal static class TaskFhirMapper
{
    /// <summary>The code system of CareBridge's task types, the codes of <see cref="TaskTypeCodes"/>.</summary>
    public static readonly string TaskTypeSystem = FhirConventions.CodeSystem("task-type");

    /// <summary>The identifier system of a monitoring alert, which the export does not serve.</summary>
    public const string AlertSystem = FhirConventions.CanonicalBase + "/sid/alert";

    /// <summary>The identifier system of a care-plan milestone: an activity of an exported CarePlan.</summary>
    public const string MilestoneSystem = FhirConventions.CanonicalBase + "/sid/care-plan-milestone";

    /// <summary>Maps a task.</summary>
    /// <param name="task">The task.</param>
    /// <returns>The R4 resource.</returns>
    public static FhirTask Map(TaskResponse task)
    {
        ArgumentNullException.ThrowIfNull(task);

        var resource = new FhirTask
        {
            Id = FhirIds.Of(task.Id),
            Status = StatusOf(task.Status),
            Intent = FhirTask.TaskIntent.Order,
            Priority = PriorityOf(task.Priority),
            Code = FhirCodes.Concept(TaskTypeSystem, TaskTypeCodes.CodeOf(task.Type), DisplayOf(task.Type)),
            Description = task.Title,
            For = FhirReferences.PatientOfCase(task.CaseId),
            AuthoredOnElement = new FhirDateTime(task.OpenedAt),
            LastModifiedElement = new FhirDateTime(LastModified(task)),
            Restriction = new FhirTask.RestrictionComponent { Period = new Period { EndElement = new FhirDateTime(task.DueAt) } },
        };

        if (task.Overdue)
        {
            resource.BusinessStatus = new CodeableConcept { Text = "Overdue" };
        }

        if (task.StartedAt is { } started)
        {
            resource.ExecutionPeriod = new Period
            {
                StartElement = new FhirDateTime(started),
                EndElement = task.CompletedAt is { } completed ? new FhirDateTime(completed) : null,
            };
        }

        if (task.AssigneeId is { } assignee)
        {
            resource.Owner = FhirReferences.User(assignee);
        }

        if (task.AlertId is { } alertId)
        {
            resource.ReasonReference = new ResourceReference { Identifier = new Identifier(AlertSystem, FhirIds.Of(alertId)) };
        }

        if (task.MilestoneId is { } milestoneId)
        {
            resource.BasedOn = [new ResourceReference { Identifier = new Identifier(MilestoneSystem, FhirIds.Of(milestoneId)) }];
        }

        if (!string.IsNullOrWhiteSpace(task.Description))
        {
            resource.Note = [new Annotation { Text = new Markdown(task.Description) }];
        }

        return resource;
    }

    /// <summary>R4's task status of a task status.</summary>
    /// <param name="status">The status.</param>
    /// <returns>The R4 status.</returns>
    public static FhirTask.TaskStatus StatusOf(CareTaskStatus status) => status switch
    {
        CareTaskStatus.Open => FhirTask.TaskStatus.Ready,
        CareTaskStatus.InProgress => FhirTask.TaskStatus.InProgress,
        CareTaskStatus.Completed => FhirTask.TaskStatus.Completed,
        CareTaskStatus.Deferred => FhirTask.TaskStatus.OnHold,
        CareTaskStatus.Canceled => FhirTask.TaskStatus.Cancelled,
        _ => throw new UnreachableException($"Unknown task status {status}."),
    };

    /// <summary>R4's request priority of a task priority: routine, urgent, asap, stat.</summary>
    /// <param name="priority">The priority.</param>
    /// <returns>The R4 priority.</returns>
    public static RequestPriority PriorityOf(TaskPriority priority) => priority switch
    {
        TaskPriority.Low => RequestPriority.Routine,
        TaskPriority.Medium => RequestPriority.Urgent,
        TaskPriority.High => RequestPriority.Asap,
        TaskPriority.Urgent => RequestPriority.Stat,
        _ => throw new UnreachableException($"Unknown task priority {priority}."),
    };

    private static string DisplayOf(TaskType type) => type switch
    {
        TaskType.AlertFollowUp => "Alert follow-up",
        TaskType.MissedMilestoneFollowUp => "Missed milestone follow-up",
        TaskType.Manual => "Manual task",
        _ => throw new UnreachableException($"Unknown task type {type}."),
    };

    /// <summary>The latest of the task's own timestamps: when it last changed, as far as the task records.</summary>
    private static DateTimeOffset LastModified(TaskResponse task) =>
        new[] { task.OpenedAt, task.AssignedAt, task.StartedAt, task.DeferredAt, task.CompletedAt, task.CanceledAt }
            .OfType<DateTimeOffset>()
            .Max();
}
