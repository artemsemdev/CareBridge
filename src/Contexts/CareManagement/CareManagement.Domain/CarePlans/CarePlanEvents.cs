using CareManagement.Domain.Common;

namespace CareManagement.Domain.CarePlans;

/// <summary>A care plan was created from a template, in <see cref="CarePlanStatus.Draft"/>.</summary>
/// <param name="CarePlanId">The care plan.</param>
/// <param name="CaseId">The case it belongs to.</param>
/// <param name="TemplateCode">The template code.</param>
/// <param name="TemplateVersion">The template version.</param>
/// <param name="OccurredAt">When the plan was created.</param>
public sealed record CarePlanDrafted(Guid CarePlanId, Guid CaseId, string TemplateCode, int TemplateVersion, DateTimeOffset OccurredAt)
    : IDomainEvent;

/// <summary>A care plan moved from Draft to Active; its milestones are tracked from now on.</summary>
/// <param name="CarePlanId">The care plan.</param>
/// <param name="CaseId">The case it belongs to.</param>
/// <param name="OccurredAt">When the plan was activated.</param>
public sealed record CarePlanActivated(Guid CarePlanId, Guid CaseId, DateTimeOffset OccurredAt) : IDomainEvent;

/// <summary>Every milestone of an active care plan reached a terminal status, so the plan moved to Completed.</summary>
/// <param name="CarePlanId">The care plan.</param>
/// <param name="CaseId">The case it belongs to.</param>
/// <param name="OccurredAt">When the last milestone was resolved.</param>
public sealed record CarePlanCompleted(Guid CarePlanId, Guid CaseId, DateTimeOffset OccurredAt) : IDomainEvent;

/// <summary>A care plan moved from Draft or Active to Canceled. The reason stays on the plan.</summary>
/// <param name="CarePlanId">The care plan.</param>
/// <param name="CaseId">The case it belongs to.</param>
/// <param name="From">The status before the cancellation, Draft or Active.</param>
/// <param name="OccurredAt">When the plan was canceled.</param>
public sealed record CarePlanCanceled(Guid CarePlanId, Guid CaseId, CarePlanStatus From, DateTimeOffset OccurredAt) : IDomainEvent;

/// <summary>A pending milestone reached its due date and moved to Due.</summary>
/// <param name="CarePlanId">The care plan.</param>
/// <param name="CaseId">The case it belongs to.</param>
/// <param name="MilestoneId">The milestone.</param>
/// <param name="MilestoneCode">The milestone code.</param>
/// <param name="DueOn">The due date.</param>
/// <param name="OccurredAt">When the milestone was marked due.</param>
public sealed record MilestoneBecameDue(Guid CarePlanId, Guid CaseId, Guid MilestoneId, string MilestoneCode, DateOnly DueOn, DateTimeOffset OccurredAt)
    : IDomainEvent;

/// <summary>A pending or due milestone was completed, or a missed one was completed late (#79).</summary>
/// <param name="CarePlanId">The care plan.</param>
/// <param name="CaseId">The case it belongs to.</param>
/// <param name="MilestoneId">The milestone.</param>
/// <param name="MilestoneCode">The milestone code.</param>
/// <param name="From">The status before completion: Pending, Due, or Missed for a late completion.</param>
/// <param name="Source">What completed it.</param>
/// <param name="OccurredAt">When it was completed.</param>
public sealed record MilestoneCompleted(
    Guid CarePlanId,
    Guid CaseId,
    Guid MilestoneId,
    string MilestoneCode,
    MilestoneStatus From,
    MilestoneSource Source,
    DateTimeOffset OccurredAt) : IDomainEvent;

/// <summary>A pending or due milestone was skipped. The reason stays on the milestone.</summary>
/// <param name="CarePlanId">The care plan.</param>
/// <param name="CaseId">The case it belongs to.</param>
/// <param name="MilestoneId">The milestone.</param>
/// <param name="MilestoneCode">The milestone code.</param>
/// <param name="From">The status before it was skipped, Pending or Due.</param>
/// <param name="OccurredAt">When it was skipped.</param>
public sealed record MilestoneSkipped(Guid CarePlanId, Guid CaseId, Guid MilestoneId, string MilestoneCode, MilestoneStatus From, DateTimeOffset OccurredAt)
    : IDomainEvent;

/// <summary>A due milestone was not done in time and moved to Missed.</summary>
/// <param name="CarePlanId">The care plan.</param>
/// <param name="CaseId">The case it belongs to.</param>
/// <param name="MilestoneId">The milestone.</param>
/// <param name="MilestoneCode">The milestone code.</param>
/// <param name="DueOn">The due date it missed.</param>
/// <param name="OccurredAt">When it was marked missed.</param>
public sealed record MilestoneMissed(Guid CarePlanId, Guid CaseId, Guid MilestoneId, string MilestoneCode, DateOnly DueOn, DateTimeOffset OccurredAt)
    : IDomainEvent;
