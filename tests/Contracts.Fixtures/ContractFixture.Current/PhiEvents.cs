using System.Text.Json.Serialization;
using CareBridge.BuildingBlocks.Contracts;

namespace ContractFixture.Current;

/// <summary>
/// Leaks PHI on purpose: every property except <see cref="CaseId"/> and <see cref="OutcomeCode"/> must be reported
/// by the PHI guard. The type carries no data; there is nothing real (or synthetic) in it.
/// </summary>
[IntegrationEvent("carebridge.fixture.patient-contacted", version: 1)]
public sealed record PatientContacted(
    Guid CaseId,
    string PatientName,
    string Email,
    DateOnly DateOfBirth,
    string Notes,
    string Outcome,
    string OutcomeCode,
    ContactAddress HomeAddress,
    DateTime ContactedAt,
    IReadOnlyDictionary<string, string> Attributes,
    [property: JsonPropertyName("phone")] string ChannelCode) : IIntegrationEvent;

/// <summary>A nested record whose fields are PHI.</summary>
public sealed record ContactAddress(string Street, string PostalCode);

/// <summary>A clean event: identifiers, enums, codes, numbers and timestamps only. The PHI guard must accept it.</summary>
[IntegrationEvent("carebridge.fixture.case-reviewed", version: 1)]
public sealed record CaseReviewed(
    Guid CaseId,
    ReviewOutcome Outcome,
    string ReviewReasonCode,
    IReadOnlyList<string> FlagCodes,
    IReadOnlyList<ReviewFinding> Findings,
    int Score,
    decimal? RiskIndex,
    bool EscalationNeeded,
    DateTimeOffset ReviewedAt,
    Guid? ReviewerUserId = null) : IIntegrationEvent;

public enum ReviewOutcome
{
    NoAction,
    FollowUp,
    Escalated,
}

/// <summary>A nested record made of allowed field kinds.</summary>
public sealed record ReviewFinding(Guid FindingId, string FindingCode, DateTimeOffset RecordedAt);
