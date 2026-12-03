using CareBridge.BuildingBlocks.Contracts;

namespace CareManagement.Contracts;

/// <summary>
/// Published when a case's care plan is activated (at intake), with every milestone and its due date, so consumers can
/// follow the plan from their own projection instead of calling care-management (ADR-014, F9). Milestone titles are free
/// text and are not published: the milestone code names the step within the template.
/// </summary>
/// <param name="CarePlanId">The care plan.</param>
/// <param name="CaseId">The case the plan belongs to.</param>
/// <param name="TemplateCode">The care plan template, which is the care pathway, for example <c>heart-failure</c>.</param>
/// <param name="TemplateVersion">The template version the plan was created from.</param>
/// <param name="Milestones">The plan's milestones, in plan order.</param>
/// <param name="ActivatedAt">When the plan was activated, in UTC.</param>
[IntegrationEvent("carebridge.care-management.care-plan-activated", version: 1)]
public sealed record CarePlanActivated(
    Guid CarePlanId,
    Guid CaseId,
    string TemplateCode,
    int TemplateVersion,
    IReadOnlyList<PlannedMilestone> Milestones,
    DateTimeOffset ActivatedAt) : IIntegrationEvent;
