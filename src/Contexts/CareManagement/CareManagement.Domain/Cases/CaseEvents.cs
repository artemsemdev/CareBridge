using CareManagement.Domain.Common;

namespace CareManagement.Domain.Cases;

/// <summary>A case was opened at intake, in <see cref="CaseStatus.Open"/>.</summary>
/// <param name="CaseId">The case.</param>
/// <param name="PatientRef">The opaque patient reference.</param>
/// <param name="DischargedOn">The discharge date.</param>
/// <param name="OccurredAt">When the case was opened.</param>
public sealed record CaseOpened(Guid CaseId, PatientRef PatientRef, DateOnly DischargedOn, DateTimeOffset OccurredAt) : IDomainEvent;

/// <summary>A case moved from one status to another. Raised once per successful transition.</summary>
/// <param name="CaseId">The case.</param>
/// <param name="From">The status before the transition.</param>
/// <param name="To">The status after the transition.</param>
/// <param name="Outcome">The closing outcome when <paramref name="To"/> is <see cref="CaseStatus.Closed"/>; otherwise <see langword="null"/>.</param>
/// <param name="OccurredAt">When the transition happened.</param>
public sealed record CaseStatusChanged(Guid CaseId, CaseStatus From, CaseStatus To, CaseOutcome? Outcome, DateTimeOffset OccurredAt) : IDomainEvent;
