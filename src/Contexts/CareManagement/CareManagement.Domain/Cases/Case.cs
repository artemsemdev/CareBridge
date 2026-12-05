using System.Diagnostics.CodeAnalysis;
using CareManagement.Domain.Common;

namespace CareManagement.Domain.Cases;

/// <summary>
/// A patient's episode of post-discharge care: who (an opaque <see cref="PatientRef"/>), why (the primary
/// <see cref="DiagnosisCode"/>) and since when (the <see cref="DischargeDate"/>), and where follow-up stands.
/// </summary>
/// <remarks>
/// <para>
/// State machine (context README): Open → Active (<see cref="Activate"/>), Active → OnHold (<see cref="PutOnHold"/>),
/// OnHold → Active (<see cref="Resume"/>), Open/Active/OnHold → Closed (<see cref="Close"/>), Active/OnHold →
/// Readmitted (<see cref="MarkReadmitted"/>). Closed and Readmitted are terminal. Any other move returns
/// <see cref="DomainError.InvalidTransition"/> and changes nothing.
/// </para>
/// <para>
/// The case does not reference its care plan; the plan references the case. Activating, closing and readmitting
/// also affect the plan, so the application layer runs them through <see cref="Policies.CaseLifecyclePolicy"/>.
/// </para>
/// </remarks>
[SuppressMessage(
    "Naming",
    "CA1716:Identifiers should not match keywords",
    Justification = "Case is the ubiquitous-language name of the aggregate (ADR-014). Only C# consumes it; C# callers write @case for variables.")]
public sealed class Case : AggregateRoot
{
    private const string EntityName = nameof(Case);

    private Case(Guid id, PatientRef patientRef, DiagnosisCode primaryDiagnosis, DischargeDate dischargeDate, DateTimeOffset now)
        : base(id)
    {
        PatientRef = patientRef;
        PrimaryDiagnosis = primaryDiagnosis;
        DischargeDate = dischargeDate;
        Status = CaseStatus.Open;
        OpenedAt = now;
        StatusChangedAt = now;
    }

#pragma warning disable CS8618 // The object-relational mapper sets every property when it materializes a case (#63).
    private Case()
    {
    }
#pragma warning restore CS8618

    /// <summary>Gets the opaque reference to the patient.</summary>
    public PatientRef PatientRef { get; }

    /// <summary>Gets the primary diagnosis that led to the admission.</summary>
    public DiagnosisCode PrimaryDiagnosis { get; }

    /// <summary>Gets the date the patient was discharged.</summary>
    public DischargeDate DischargeDate { get; }

    /// <summary>Gets the current status.</summary>
    public CaseStatus Status { get; private set; }

    /// <summary>Gets when the case was opened.</summary>
    public DateTimeOffset OpenedAt { get; }

    /// <summary>Gets when the status last changed; <see cref="OpenedAt"/> until the first transition.</summary>
    public DateTimeOffset StatusChangedAt { get; private set; }

    /// <summary>Gets why the case is on hold; <see langword="null"/> unless <see cref="Status"/> is OnHold.</summary>
    public Reason? HoldReason { get; private set; }

    /// <summary>Gets why the case was closed; <see langword="null"/> unless <see cref="Status"/> is Closed.</summary>
    public CaseOutcome? Outcome { get; private set; }

    /// <summary>Gets when the case reached a terminal status, Closed or Readmitted.</summary>
    public DateTimeOffset? EndedAt { get; private set; }

    /// <summary>Gets a value indicating whether the case is Closed or Readmitted and can no longer change.</summary>
    public bool IsTerminal => Status is CaseStatus.Closed or CaseStatus.Readmitted;

    /// <summary>Opens a case at intake, in <see cref="CaseStatus.Open"/>, and raises <see cref="CaseOpened"/>.</summary>
    /// <param name="patientRef">The patient reference.</param>
    /// <param name="primaryDiagnosis">The primary diagnosis.</param>
    /// <param name="dischargeDate">The discharge date, already checked against <paramref name="now"/>.</param>
    /// <param name="now">The current time.</param>
    /// <returns>The new case.</returns>
    public static Case Open(PatientRef patientRef, DiagnosisCode primaryDiagnosis, DischargeDate dischargeDate, DateTimeOffset now) =>
        Open(Guid.CreateVersion7(now), patientRef, primaryDiagnosis, dischargeDate, now);

    /// <summary>
    /// Opens a case with a given id: the demo caseload's fixed ids, which the other contexts' demo data and the device
    /// simulator share (docs/developer/demo-data.md), from the demo seeder or from the synthetic data generator through
    /// intake's optional <c>id</c> (#99). Intake without one generates the id.
    /// </summary>
    /// <param name="id">The case id; not <see cref="Guid.Empty"/>.</param>
    /// <param name="patientRef">The patient reference.</param>
    /// <param name="primaryDiagnosis">The primary diagnosis.</param>
    /// <param name="dischargeDate">The discharge date, already checked against <paramref name="now"/>.</param>
    /// <param name="now">The current time.</param>
    /// <returns>The new case.</returns>
    /// <exception cref="ArgumentException"><paramref name="id"/> is empty.</exception>
    public static Case Open(Guid id, PatientRef patientRef, DiagnosisCode primaryDiagnosis, DischargeDate dischargeDate, DateTimeOffset now)
    {
        if (id == Guid.Empty)
        {
            throw new ArgumentException("A case id cannot be empty.", nameof(id));
        }

        ArgumentNullException.ThrowIfNull(patientRef);
        ArgumentNullException.ThrowIfNull(primaryDiagnosis);
        ArgumentNullException.ThrowIfNull(dischargeDate);

        var @case = new Case(id, patientRef, primaryDiagnosis, dischargeDate, now);
        @case.Raise(new CaseOpened(@case.Id, patientRef, dischargeDate.Value, now));
        return @case;
    }

    /// <summary>
    /// Gets the status an action leads to from a status, or <see langword="null"/> when the action is not allowed
    /// there. This is the case state machine.
    /// </summary>
    /// <param name="from">The current status.</param>
    /// <param name="action">The action.</param>
    /// <returns>The target status, or <see langword="null"/>.</returns>
    public static CaseStatus? TargetStatus(CaseStatus from, CaseAction action) => (from, action) switch
    {
        (CaseStatus.Open, CaseAction.Activate) => CaseStatus.Active,
        (CaseStatus.Active, CaseAction.PutOnHold) => CaseStatus.OnHold,
        (CaseStatus.OnHold, CaseAction.Resume) => CaseStatus.Active,
        (CaseStatus.Open or CaseStatus.Active or CaseStatus.OnHold, CaseAction.Close) => CaseStatus.Closed,
        (CaseStatus.Active or CaseStatus.OnHold, CaseAction.MarkReadmitted) => CaseStatus.Readmitted,
        _ => null,
    };

    /// <summary>Activates the case: Open → Active. Run it through <see cref="Policies.CaseLifecyclePolicy.ActivateCarePlan"/>.</summary>
    /// <param name="now">The current time.</param>
    /// <returns>The transition, or <see cref="DomainError.InvalidTransition"/>.</returns>
    public Result<Transition<CaseStatus>> Activate(DateTimeOffset now) => Apply(CaseAction.Activate, now);

    /// <summary>Pauses follow-up: Active → OnHold.</summary>
    /// <param name="reason">Why follow-up is paused. Stored on the case, not in the event.</param>
    /// <param name="now">The current time.</param>
    /// <returns>The transition, or <see cref="DomainError.InvalidTransition"/>.</returns>
    public Result<Transition<CaseStatus>> PutOnHold(Reason reason, DateTimeOffset now)
    {
        ArgumentNullException.ThrowIfNull(reason);
        return Apply(CaseAction.PutOnHold, now, holdReason: reason);
    }

    /// <summary>Resumes follow-up: OnHold → Active. Clears the hold reason.</summary>
    /// <param name="now">The current time.</param>
    /// <returns>The transition, or <see cref="DomainError.InvalidTransition"/>.</returns>
    public Result<Transition<CaseStatus>> Resume(DateTimeOffset now) => Apply(CaseAction.Resume, now);

    /// <summary>
    /// Closes the case: Open, Active or OnHold → Closed. Run it through
    /// <see cref="Policies.CaseLifecyclePolicy.CloseCase"/> so the care plan is canceled with it.
    /// </summary>
    /// <param name="outcome">Why the case is closed.</param>
    /// <param name="now">The current time.</param>
    /// <returns>
    /// The transition, <see cref="DomainError.ValidationFailed"/> for an undefined outcome, or
    /// <see cref="DomainError.InvalidTransition"/>.
    /// </returns>
    public Result<Transition<CaseStatus>> Close(CaseOutcome outcome, DateTimeOffset now)
    {
        if (!Enum.IsDefined(outcome))
        {
            return new DomainError.ValidationFailed("outcome", "The outcome is not a known case outcome.");
        }

        return Apply(CaseAction.Close, now, outcome: outcome);
    }

    /// <summary>
    /// Ends the case because the patient was readmitted: Active or OnHold → Readmitted. Run it through
    /// <see cref="Policies.CaseLifecyclePolicy.MarkCaseReadmitted"/> so the care plan is canceled with it.
    /// </summary>
    /// <param name="now">The current time.</param>
    /// <returns>The transition, or <see cref="DomainError.InvalidTransition"/>.</returns>
    public Result<Transition<CaseStatus>> MarkReadmitted(DateTimeOffset now) => Apply(CaseAction.MarkReadmitted, now);

    /// <summary>Checks an action against the state machine without changing anything.</summary>
    /// <param name="action">The action.</param>
    /// <returns><see langword="null"/> when the action is allowed; otherwise the error it would return.</returns>
    internal DomainError? Check(CaseAction action) =>
        TargetStatus(Status, action) is null
            ? new DomainError.InvalidTransition(EntityName, Id, Status.ToString(), action.ToString())
            : null;

    private Result<Transition<CaseStatus>> Apply(
        CaseAction action,
        DateTimeOffset now,
        Reason? holdReason = null,
        CaseOutcome? outcome = null)
    {
        if (TargetStatus(Status, action) is not { } target)
        {
            return new DomainError.InvalidTransition(EntityName, Id, Status.ToString(), action.ToString());
        }

        var from = Status;
        Status = target;
        StatusChangedAt = now;
        HoldReason = holdReason;
        Outcome = outcome;
        if (IsTerminal)
        {
            EndedAt = now;
        }

        Raise(new CaseStatusChanged(Id, from, target, outcome, now));
        return new Transition<CaseStatus>(from, target);
    }
}
