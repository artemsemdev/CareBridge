using System.ComponentModel;
using CareBridge.BuildingBlocks.Api.Concurrency;
using CareManagement.Domain.CarePlans;
using CareManagement.Domain.Cases;

namespace CareManagement.Api.Features.Shared;

/// <summary>
/// The representation of one case, with a summary of its current care plan: the body of <c>POST /api/v1/cases</c>,
/// <c>GET /api/v1/cases/{id}</c> and <c>POST /api/v1/cases/{id}:transition</c>. The response's <c>ETag</c> header is the
/// version of the case; send it back in <c>If-Match</c> to change the case.
/// </summary>
/// <param name="Id">The case id.</param>
/// <param name="PatientRef">The synthetic patient reference.</param>
/// <param name="PrimaryDiagnosis">The primary diagnosis, an ICD-10-CM code.</param>
/// <param name="DischargeDate">The discharge date.</param>
/// <param name="Status">Where follow-up stands.</param>
/// <param name="OpenedAt">When the case was opened.</param>
/// <param name="StatusChangedAt">When the status last changed.</param>
/// <param name="HoldReason">Why the case is on hold; only while it is.</param>
/// <param name="Outcome">Why the case was closed; only once it is.</param>
/// <param name="EndedAt">When the case was closed or the patient readmitted.</param>
/// <param name="CarePlan">The current care plan, if the case has one.</param>
internal sealed record CaseResponse(
    Guid Id,
    [property: Description("The synthetic patient reference: PT- and 6 to 10 digits.")] string PatientRef,
    [property: Description("The primary diagnosis, an ICD-10-CM code in dotted form.")] string PrimaryDiagnosis,
    DateOnly DischargeDate,
    CaseStatus Status,
    DateTimeOffset OpenedAt,
    DateTimeOffset StatusChangedAt,
    [property: Description("Why follow-up is paused. Present only while the case is on hold.")] string? HoldReason,
    [property: Description("Why the case was closed. Present only once the case is closed.")] CaseOutcome? Outcome,
    [property: Description("When the case was closed or the patient readmitted.")] DateTimeOffset? EndedAt,
    [property: Description("The case's current care plan.")] CarePlanSummary? CarePlan)
{
    /// <summary>Maps a case and its current plan.</summary>
    /// <param name="case">The case.</param>
    /// <param name="plan">Its current plan, if any.</param>
    /// <returns>The representation.</returns>
    public static CaseResponse From(Case @case, CarePlan? plan) => new(
        @case.Id,
        @case.PatientRef.Value,
        @case.PrimaryDiagnosis.Value,
        @case.DischargeDate.Value,
        @case.Status,
        @case.OpenedAt,
        @case.StatusChangedAt,
        @case.HoldReason?.Value,
        @case.Outcome,
        @case.EndedAt,
        plan is null ? null : CarePlanSummary.From(plan));
}

/// <summary>The summary of a care plan inside <see cref="CaseResponse"/>.</summary>
/// <param name="Id">The plan id.</param>
/// <param name="TemplateCode">The code of the template the plan was created from.</param>
/// <param name="TemplateVersion">The version of that template.</param>
/// <param name="Status">Where the plan stands.</param>
/// <param name="ActivatedAt">When the plan was activated.</param>
/// <param name="EndedAt">When the plan was completed or canceled.</param>
/// <param name="Milestones">The milestones, in template order.</param>
internal sealed record CarePlanSummary(
    Guid Id,
    [property: Description("The code of the care-plan template, for example general or heart-failure.")] string TemplateCode,
    int TemplateVersion,
    CarePlanStatus Status,
    DateTimeOffset? ActivatedAt,
    DateTimeOffset? EndedAt,
    IReadOnlyList<MilestoneSummary> Milestones)
{
    /// <summary>Maps a plan.</summary>
    /// <param name="plan">The plan, with its milestones.</param>
    /// <returns>The summary.</returns>
    public static CarePlanSummary From(CarePlan plan) => new(
        plan.Id,
        plan.Template.Code,
        plan.Template.Version,
        plan.Status,
        plan.ActivatedAt,
        plan.EndedAt,
        [.. plan.Milestones.Select(MilestoneSummary.From)]);
}

/// <summary>A milestone inside <see cref="CarePlanSummary"/>.</summary>
/// <param name="Id">The milestone id.</param>
/// <param name="Code">The milestone code from the template.</param>
/// <param name="Title">What the milestone asks for.</param>
/// <param name="Kind">The kind of follow-up.</param>
/// <param name="DueDate">The date the milestone falls due.</param>
/// <param name="Status">Where the milestone stands.</param>
internal sealed record MilestoneSummary(Guid Id, string Code, string Title, MilestoneKind Kind, DateOnly DueDate, MilestoneStatus Status)
{
    /// <summary>Maps a milestone.</summary>
    /// <param name="milestone">The milestone.</param>
    /// <returns>The summary.</returns>
    public static MilestoneSummary From(Milestone milestone) =>
        new(milestone.Id, milestone.Code, milestone.Title, milestone.Kind, milestone.DueDate, milestone.Status);
}

/// <summary>A case's representation and its entity tag, made from the version of the case's row.</summary>
/// <param name="Body">The representation.</param>
/// <param name="EntityTag">The strong entity tag, quotes included.</param>
internal sealed record CaseRepresentation(CaseResponse Body, string EntityTag)
{
    /// <summary>Builds the representation of a saved or loaded case.</summary>
    /// <param name="case">The case.</param>
    /// <param name="plan">Its current plan, if any.</param>
    /// <param name="version">The version of the case's row (<c>xmin</c>).</param>
    /// <returns>The representation.</returns>
    public static CaseRepresentation From(Case @case, CarePlan? plan, uint version) =>
        new(CaseResponse.From(@case, plan), EntityTags.FromVersion(version));
}
