using System.ComponentModel;
using System.ComponentModel.DataAnnotations;
using CareManagement.Domain.CarePlans;
using CareManagement.Domain.Common;

namespace CareManagement.Api.Features.CompleteMilestone;

/// <summary>
/// The optional request body of <c>POST /api/v1/cases/{id}/care-plan/milestones/{milestoneId}:complete</c>: what completed
/// the milestone. Without a body, or without <see cref="Source"/>, a coordinator did (<c>manual</c>).
/// </summary>
/// <param name="Source">What completed the milestone: <c>manual</c>, <c>task</c> or <c>appointment</c>.</param>
/// <param name="ReferenceId">The id of the task or appointment; required for those sources and refused for manual.</param>
internal sealed record CompleteMilestoneRequest(
    [property: Description("What completed the milestone: manual (a coordinator, the default), task or appointment.")]
    [AllowedValues(null, CompleteMilestoneRequest.ManualSource, CompleteMilestoneRequest.TaskSource, CompleteMilestoneRequest.AppointmentSource)]
    string? Source = null,
    [property: Description("The id of the task or appointment that completed the milestone. Required for task and appointment, refused for manual.")]
    Guid? ReferenceId = null) : IValidatableObject
{
    /// <summary>The <c>manual</c> source.</summary>
    public const string ManualSource = "manual";

    /// <summary>The <c>task</c> source.</summary>
    public const string TaskSource = "task";

    /// <summary>The <c>appointment</c> source.</summary>
    public const string AppointmentSource = "appointment";

    private const string ReferenceRequired = "A task or appointment completion needs the referenceId of that task or appointment.";

    /// <summary>Gets the domain's source for a valid request; a missing body means a manual completion.</summary>
    /// <param name="request">The request, or <see langword="null"/> when there was no body.</param>
    /// <returns>The source, or the domain's refusal of an empty reference id.</returns>
    public static Result<MilestoneSource> ToSource(CompleteMilestoneRequest? request) => request switch
    {
        { Source: TaskSource, ReferenceId: { } taskId } => MilestoneSource.FromTask(taskId),
        { Source: AppointmentSource, ReferenceId: { } appointmentId } => MilestoneSource.FromAppointment(appointmentId),
        { Source: TaskSource or AppointmentSource } => new DomainError.ValidationFailed("referenceId", ReferenceRequired),
        _ => MilestoneSource.Manual,
    };

    public IEnumerable<ValidationResult> Validate(ValidationContext validationContext)
    {
        // Runs only after [AllowedValues] passed, so Source is null or one of the three sources.
        if (Source is TaskSource or AppointmentSource)
        {
            if (ReferenceId is null || ReferenceId == Guid.Empty)
            {
                yield return new ValidationResult(ReferenceRequired, [nameof(ReferenceId)]);
            }
        }
        else if (ReferenceId is not null)
        {
            yield return new ValidationResult("A referenceId is accepted only for a task or appointment completion.", [nameof(ReferenceId)]);
        }
    }
}
