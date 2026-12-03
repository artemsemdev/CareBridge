using System.ComponentModel;
using CareBridge.BuildingBlocks.Api.Concurrency;
using CareManagement.Domain.CarePlans;

namespace CareManagement.Api.Features.Shared;

/// <summary>
/// The representation of a case's current care plan in full: the body of <c>GET /api/v1/cases/{id}/care-plan</c> and of
/// the milestone commands. The response's <c>ETag</c> header is the version of the plan, which changes with the plan and
/// with any of its milestones; send it back in <c>If-Match</c> to complete or skip a milestone.
/// </summary>
/// <param name="Id">The plan id.</param>
/// <param name="CaseId">The case the plan belongs to.</param>
/// <param name="TemplateCode">The code of the template the plan was created from.</param>
/// <param name="TemplateVersion">The version of that template.</param>
/// <param name="Status">Where the plan stands.</param>
/// <param name="CreatedAt">When the plan was created.</param>
/// <param name="ActivatedAt">When the plan was activated.</param>
/// <param name="EndedAt">When the plan was completed or canceled.</param>
/// <param name="CancellationReason">Why the plan was canceled.</param>
/// <param name="Progress">How many milestones are in each status.</param>
/// <param name="Milestones">The milestones, in template order.</param>
internal sealed record CarePlanResponse(
    Guid Id,
    Guid CaseId,
    [property: Description("The code of the care-plan template, for example general or heart-failure.")] string TemplateCode,
    [property: Description("The version of the template the plan was created from.")] int TemplateVersion,
    [property: Description("Where the plan stands. An active plan completes by itself when every milestone is completed, skipped or missed.")]
    CarePlanStatus Status,
    DateTimeOffset CreatedAt,
    DateTimeOffset? ActivatedAt,
    [property: Description("When the plan was completed or canceled.")] DateTimeOffset? EndedAt,
    [property: Description("Why the plan was canceled. Present only once it is.")] string? CancellationReason,
    CarePlanProgress Progress,
    [property: Description("The milestones, in the order of the template.")] IReadOnlyList<MilestoneResponse> Milestones)
{
    /// <summary>Maps a plan.</summary>
    /// <param name="plan">The plan, with its milestones.</param>
    /// <returns>The representation.</returns>
    public static CarePlanResponse From(CarePlan plan) => new(
        plan.Id,
        plan.CaseId,
        plan.Template.Code,
        plan.Template.Version,
        plan.Status,
        plan.CreatedAt,
        plan.ActivatedAt,
        plan.EndedAt,
        plan.CancellationReason?.Value,
        CarePlanProgress.From(plan.Milestones),
        [.. plan.Milestones.Select(MilestoneResponse.From)]);
}

/// <summary>How many milestones of a plan are in each status.</summary>
/// <param name="Total">All milestones.</param>
/// <param name="Pending">Not due yet.</param>
/// <param name="Due">Due and not done.</param>
/// <param name="Completed">Done.</param>
/// <param name="Skipped">Skipped by a coordinator.</param>
/// <param name="Missed">Not done in time.</param>
internal sealed record CarePlanProgress(
    [property: Description("All milestones of the plan.")] int Total,
    int Pending,
    int Due,
    int Completed,
    int Skipped,
    int Missed)
{
    /// <summary>Counts the milestones by status.</summary>
    /// <param name="milestones">The milestones.</param>
    /// <returns>The counts.</returns>
    public static CarePlanProgress From(IReadOnlyCollection<Milestone> milestones) => new(
        milestones.Count,
        Count(milestones, MilestoneStatus.Pending),
        Count(milestones, MilestoneStatus.Due),
        Count(milestones, MilestoneStatus.Completed),
        Count(milestones, MilestoneStatus.Skipped),
        Count(milestones, MilestoneStatus.Missed));

    private static int Count(IEnumerable<Milestone> milestones, MilestoneStatus status) =>
        milestones.Count(milestone => milestone.Status == status);
}

/// <summary>A milestone inside <see cref="CarePlanResponse"/>, with how it was resolved.</summary>
/// <param name="Id">The milestone id.</param>
/// <param name="Code">The milestone code from the template.</param>
/// <param name="Title">What the milestone asks for.</param>
/// <param name="Kind">The kind of follow-up.</param>
/// <param name="DueDate">The date the milestone falls due.</param>
/// <param name="Status">Where the milestone stands.</param>
/// <param name="BecameDueAt">When the milestone became due.</param>
/// <param name="ResolvedAt">When the milestone was completed, skipped or missed.</param>
/// <param name="CompletedBy">What completed the milestone.</param>
/// <param name="SkipReason">Why the milestone was skipped.</param>
internal sealed record MilestoneResponse(
    Guid Id,
    [property: Description("The milestone code from the template, for example follow-up-call-48h.")] string Code,
    string Title,
    MilestoneKind Kind,
    [property: Description("The calendar date the milestone falls due. It becomes due at 00:00 UTC on that date.")] DateOnly DueDate,
    MilestoneStatus Status,
    [property: Description("When the milestone became due. Absent while it is pending, and when it was resolved before its due date.")]
    DateTimeOffset? BecameDueAt,
    [property: Description("When the milestone was completed, skipped or missed.")] DateTimeOffset? ResolvedAt,
    [property: Description("What completed the milestone. Present only once it is completed.")] MilestoneSourceResponse? CompletedBy,
    [property: Description("Why the milestone was skipped. Present only once it is skipped.")] string? SkipReason)
{
    /// <summary>Maps a milestone.</summary>
    /// <param name="milestone">The milestone.</param>
    /// <returns>The representation.</returns>
    public static MilestoneResponse From(Milestone milestone) => new(
        milestone.Id,
        milestone.Code,
        milestone.Title,
        milestone.Kind,
        milestone.DueDate,
        milestone.Status,
        milestone.BecameDueAt,
        milestone.ResolvedAt,
        milestone.CompletedBy is { } source ? new MilestoneSourceResponse(source.Kind, source.ReferenceId) : null,
        milestone.SkipReason?.Value);
}

/// <summary>What completed a milestone.</summary>
/// <param name="Kind">A coordinator (manual), a task or an appointment.</param>
/// <param name="ReferenceId">The id of the task or appointment.</param>
internal sealed record MilestoneSourceResponse(
    MilestoneSourceKind Kind,
    [property: Description("The id of the task or appointment that completed the milestone; absent for a manual completion.")] Guid? ReferenceId);

/// <summary>A plan's representation and its entity tag, made from the version of the plan's row.</summary>
/// <param name="Body">The representation.</param>
/// <param name="EntityTag">The strong entity tag, quotes included.</param>
internal sealed record CarePlanRepresentation(CarePlanResponse Body, string EntityTag)
{
    /// <summary>Builds the representation of a saved or loaded plan.</summary>
    /// <param name="plan">The plan, with its milestones.</param>
    /// <param name="version">The version of the plan's row (<c>xmin</c>).</param>
    /// <returns>The representation.</returns>
    public static CarePlanRepresentation From(CarePlan plan, uint version) =>
        new(CarePlanResponse.From(plan), EntityTags.FromVersion(version));
}
