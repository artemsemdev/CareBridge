using CareBridge.BuildingBlocks.Contracts;

namespace Audit.Contracts;

/// <summary>
/// A user read a patient's case through the BFF (#85): access auditing, the read side of the audit trail, which the
/// integration events of the other contexts (all writes) do not cover. The audit context owns the contract and is its
/// only consumer (subscription <c>audit</c>); the BFF publishes it, because every browser read passes through its proxy
/// and no context sees the other contexts' reads.
/// </summary>
/// <remarks>
/// <para>
/// <b>When.</b> After a <c>GET</c> of a case-scoped route of the BFF's audited-route table answered <c>2xx</c>: a case,
/// its care plan, observations, alerts, tasks, appointments or timeline. A denied or failed read discloses nothing and
/// is not an access. List views without a case (the case list, the work queue) are not audited per item.
/// </para>
/// <para>
/// <b>Aggregated.</b> One event per user and case per window (5 minutes by default, <c>Bff:AccessAudit:Window</c>):
/// opening a case reads several routes at once, and the SPA re-reads them on focus and on every live update. The event
/// names the route of the first read in the window. See docs/architecture/audit-log.md, section 7.
/// </para>
/// <para>
/// <b>PHI minimization</b> (docs/architecture/event-contract-policy.md, section 4): ids, a route template and a purpose
/// code. Never the URL as requested (its query could hold anything), a name, a role or anything the response held.
/// </para>
/// </remarks>
/// <param name="CaseId">The case that was read.</param>
/// <param name="AccessedByUserId">The user who read it: <c>SubjectUserIds.FromSubject(sub)</c>, never a name.</param>
/// <param name="RouteKey">
/// The route template of the read, from the BFF's audited-route table, for example
/// <c>/api/care-management/v1/cases/{caseId}</c> or <c>/api/coordination/v1/tasks?caseId={caseId}</c>.
/// </param>
/// <param name="PurposeCode">
/// Why the user read it, from their role: <c>treatment</c> (care coordinators and clinicians), <c>operations</c>
/// (operations managers) or <c>unspecified</c>. HL7 v3 PurposeOfUse <c>TREAT</c> and <c>HOPERAT</c>.
/// </param>
/// <param name="AccessedAt">When the read was answered, in UTC.</param>
[IntegrationEvent("carebridge.audit.patient-record-accessed", version: 1)]
public sealed record PatientRecordAccessed(
    Guid CaseId,
    Guid AccessedByUserId,
    string RouteKey,
    string PurposeCode,
    DateTimeOffset AccessedAt) : IIntegrationEvent;
