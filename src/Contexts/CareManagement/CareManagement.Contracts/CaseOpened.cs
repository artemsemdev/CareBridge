using CareBridge.BuildingBlocks.Contracts;

namespace CareManagement.Contracts;

/// <summary>
/// Published when a case is opened at intake, in the same transaction as the case (transactional outbox). Intake
/// activates the case's care plan in the same command, so <see cref="CaseStatusChanged"/> (Open to Active) and
/// <see cref="CarePlanActivated"/> come from the same commit.
/// </summary>
/// <remarks>
/// PHI minimization (docs/architecture/event-contract-policy.md, section 4): the event carries no patient identifier.
/// The case's patient reference would be an external record number in a real deployment, which the policy keeps off the
/// bus, and no consumer needs the patient: monitoring and coordination work per case, and a screen that shows the patient
/// resolves the case through the BFF at read time. The primary diagnosis is not published either; the care pathway it
/// selected travels as <see cref="CarePlanActivated.TemplateCode"/>.
/// </remarks>
/// <param name="CaseId">The case.</param>
/// <param name="DischargedOn">The discharge date the follow-up window counts from.</param>
/// <param name="OpenedAt">When the case was opened, in UTC.</param>
[IntegrationEvent("carebridge.care-management.case-opened", version: 1)]
public sealed record CaseOpened(Guid CaseId, DateOnly DischargedOn, DateTimeOffset OpenedAt) : IIntegrationEvent;
