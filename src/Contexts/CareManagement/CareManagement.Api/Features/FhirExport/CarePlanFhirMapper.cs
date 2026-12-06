using System.Diagnostics;
using System.Globalization;
using CareBridge.BuildingBlocks.Fhir;
using CareManagement.Api.Features.Shared;
using CareManagement.Domain.CarePlans;
using Hl7.Fhir.Model;
using CarePlan = Hl7.Fhir.Model.CarePlan;

namespace CareManagement.Api.Features.FhirExport;

/// <summary>
/// Maps a care plan, as the REST API represents it (<see cref="CarePlanResponse"/>), to an R4 <c>CarePlan</c> (#115). The
/// mapping, element by element, is in the context README ("FHIR export"):
/// <list type="bullet">
/// <item><description>the plan's status and template, its activation and end as <c>period</c>, its creation as
/// <c>created</c>, a cancellation reason as a <c>note</c>;</description></item>
/// <item><description><c>subject</c>: the patient of the case (<see cref="FhirReferences.PatientOfCase"/>), not the
/// synthetic patient reference, which needs cases.read;</description></item>
/// <item><description>one <c>activity</c> per milestone, in template order: its code and title, its due date as
/// <c>scheduledTiming</c>, its status in R4's activity statuses with CareBridge's own status as <c>statusReason</c>, and
/// the task or appointment that completed it as <c>outcomeReference</c>.</description></item>
/// </list>
/// </summary>
internal static class CarePlanFhirMapper
{
    /// <summary>The code system of the milestone codes of the care-plan templates.</summary>
    public static readonly string MilestoneSystem = FhirConventions.CodeSystem("care-plan-milestone");

    /// <summary>The code system of CareBridge's milestone statuses.</summary>
    public static readonly string MilestoneStatusSystem = FhirConventions.CodeSystem("milestone-status");

    /// <summary>The identifier system of a coordination appointment, which the export does not serve.</summary>
    public const string AppointmentSystem = FhirConventions.CanonicalBase + "/sid/appointment";

    /// <summary>Maps a plan.</summary>
    /// <param name="plan">The plan.</param>
    /// <returns>The R4 resource.</returns>
    public static CarePlan Map(CarePlanResponse plan)
    {
        ArgumentNullException.ThrowIfNull(plan);

        var resource = new CarePlan
        {
            Id = FhirIds.Of(plan.Id),
            InstantiatesUri = [TemplateUri(plan.TemplateCode, plan.TemplateVersion)],
            Status = StatusOf(plan.Status),
            Intent = CarePlan.CarePlanIntent.Plan,
            Title = $"Care plan {plan.TemplateCode}, template version {plan.TemplateVersion.ToString(CultureInfo.InvariantCulture)}",
            Subject = FhirReferences.PatientOfCase(plan.CaseId),
            CreatedElement = new FhirDateTime(plan.CreatedAt),
            Activity = [.. plan.Milestones.Select(Activity)],
        };

        if (plan.ActivatedAt is not null || plan.EndedAt is not null)
        {
            resource.Period = new Period
            {
                StartElement = plan.ActivatedAt is { } start ? new FhirDateTime(start) : null,
                EndElement = plan.EndedAt is { } end ? new FhirDateTime(end) : null,
            };
        }

        if (plan.CancellationReason is { } reason)
        {
            resource.Note = [new Annotation { Text = new Markdown($"Canceled: {reason}") }];
        }

        return resource;
    }

    /// <summary>The URI of the template a plan instantiates: <c>{CanonicalBase}/care-plan-template/{code}/{version}</c>.</summary>
    /// <param name="code">The template code.</param>
    /// <param name="version">The template version.</param>
    /// <returns>The URI.</returns>
    public static string TemplateUri(string code, int version) =>
        $"{FhirConventions.CanonicalBase}/care-plan-template/{code}/{version.ToString(CultureInfo.InvariantCulture)}";

    /// <summary>R4's request status of a plan status.</summary>
    /// <param name="status">The plan status.</param>
    /// <returns>The request status.</returns>
    public static RequestStatus StatusOf(CarePlanStatus status) => status switch
    {
        CarePlanStatus.Draft => RequestStatus.Draft,
        CarePlanStatus.Active => RequestStatus.Active,
        CarePlanStatus.Completed => RequestStatus.Completed,
        CarePlanStatus.Canceled => RequestStatus.Revoked,
        _ => throw new UnreachableException($"Unknown care-plan status {status}."),
    };

    /// <summary>R4's activity status of a milestone status.</summary>
    /// <param name="status">The milestone status.</param>
    /// <returns>The activity status.</returns>
    public static CarePlan.CarePlanActivityStatus StatusOf(MilestoneStatus status) => status switch
    {
        MilestoneStatus.Pending => CarePlan.CarePlanActivityStatus.Scheduled,
        MilestoneStatus.Due => CarePlan.CarePlanActivityStatus.NotStarted,
        MilestoneStatus.Completed => CarePlan.CarePlanActivityStatus.Completed,
        MilestoneStatus.Skipped => CarePlan.CarePlanActivityStatus.Cancelled,
        MilestoneStatus.Missed => CarePlan.CarePlanActivityStatus.Stopped,
        _ => throw new UnreachableException($"Unknown milestone status {status}."),
    };

    /// <summary>CareBridge's code of a milestone status, the API's name: pending, due, completed, missed, skipped.</summary>
    /// <param name="status">The status.</param>
    /// <returns>The code.</returns>
    public static string CodeOf(MilestoneStatus status) => status.ToString().ToLowerInvariant();

    private static CarePlan.ActivityComponent Activity(MilestoneResponse milestone)
    {
        var status = FhirCodes.Concept(MilestoneStatusSystem, CodeOf(milestone.Status), milestone.Status.ToString());
        if (milestone.SkipReason is { } skipReason)
        {
            status.Text = $"Skipped: {skipReason}";
        }

        var activity = new CarePlan.ActivityComponent
        {
            Detail = new CarePlan.DetailComponent
            {
                Kind = milestone.Kind == MilestoneKind.Appointment
                    ? CarePlan.CarePlanActivityKind.Appointment
                    : CarePlan.CarePlanActivityKind.Task,
                Code = FhirCodes.Concept(MilestoneSystem, milestone.Code, milestone.Title),
                Status = StatusOf(milestone.Status),
                StatusReason = status,
                Scheduled = new Timing { EventElement = [new FhirDateTime(milestone.DueDate.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture))] },
            },
        };

        switch (milestone.CompletedBy)
        {
            case { Kind: MilestoneSourceKind.Task, ReferenceId: { } taskId }:
                activity.OutcomeReference = [FhirReferences.To("Task", taskId)];
                break;
            case { Kind: MilestoneSourceKind.Appointment, ReferenceId: { } appointmentId }:
                activity.OutcomeReference =
                [
                    new ResourceReference { Type = "Appointment", Identifier = new Identifier(AppointmentSystem, FhirIds.Of(appointmentId)) },
                ];
                break;
        }

        return activity;
    }
}
