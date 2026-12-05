namespace CareBridge.SyntheticData.Dataset;

/// <summary>
/// The synthetic demo dataset (ADR-010): what the generator populates, computed without I/O from a seed and the day it is
/// for (<see cref="DemoDatasetGenerator"/>). The same seed and day always give the same dataset. Dates count back from
/// <see cref="Today"/>; nothing lies after it except the appointments, which the API takes only in the future.
/// </summary>
/// <param name="Seed">The seed it was generated from.</param>
/// <param name="Today">The day it is for: discharge dates and readings lie before it.</param>
/// <param name="Patients">The patients, each with one case: the story and fixed patients first, then the generated ones.</param>
internal sealed record DemoDataset(int Seed, DateOnly Today, IReadOnlyList<DemoPatient> Patients)
{
    /// <summary>Gets every reading, in time order.</summary>
    public IEnumerable<DemoReading> Readings =>
        Patients.SelectMany(patient => patient.Readings).OrderBy(reading => reading.EffectiveAt).ThenBy(reading => reading.CaseId).ThenBy(reading => reading.Code, StringComparer.Ordinal);
}

/// <summary>A synthetic patient and their case. No name, no medical record number: a <c>PT-</c> reference only.</summary>
/// <param name="PatientRef">The synthetic patient reference, <c>PT-</c> and six digits.</param>
/// <param name="CaseId">The case id: fixed, from the reference (<see cref="DemoCaseIds.CaseIdOf"/>).</param>
/// <param name="Diagnosis">The primary diagnosis, an ICD-10-CM code.</param>
/// <param name="TemplateCode">The care-plan template intake selects for the diagnosis.</param>
/// <param name="DischargeDate">The discharge date, before <see cref="DemoDataset.Today"/>.</param>
/// <param name="Story">The named scenario of a story patient (<see cref="StoryScenarios"/>), or <see langword="null"/>.</param>
/// <param name="Milestones">What the care team did with each milestone of the plan.</param>
/// <param name="Readings">The home readings, after discharge and before today.</param>
/// <param name="Episodes">The readings that raise alerts, and what the care team does about the alerts.</param>
/// <param name="Tasks">The tasks a coordinator creates by hand.</param>
/// <param name="Appointments">The appointments a coordinator books, all in the future.</param>
/// <param name="Outcome">Where the case ends.</param>
internal sealed record DemoPatient(
    string PatientRef,
    Guid CaseId,
    string Diagnosis,
    string TemplateCode,
    DateOnly DischargeDate,
    string? Story,
    IReadOnlyList<DemoMilestone> Milestones,
    IReadOnlyList<DemoReading> Readings,
    IReadOnlyList<DemoEpisode> Episodes,
    IReadOnlyList<DemoTask> Tasks,
    IReadOnlyList<DemoAppointment> Appointments,
    DemoOutcome Outcome);

/// <summary>What the care team did with a milestone.</summary>
internal enum MilestonePlan
{
    /// <summary>Nothing: it is not due yet, or it is left for the scheduler to mark missed.</summary>
    LeaveOpen,

    /// <summary>A coordinator completed it.</summary>
    Complete,

    /// <summary>A coordinator skipped it, with a reason.</summary>
    Skip,
}

/// <summary>A milestone of the case's plan and what happened to it.</summary>
/// <param name="Code">The milestone code from the template.</param>
/// <param name="DueDate">The due date: discharge plus the template's days.</param>
/// <param name="Plan">What the care team did.</param>
/// <param name="SkipReason">Why it was skipped, for <see cref="MilestonePlan.Skip"/>. Synthetic.</param>
internal sealed record DemoMilestone(string Code, DateOnly DueDate, MilestonePlan Plan, string? SkipReason = null);

/// <summary>A home reading, as the batch API takes it.</summary>
/// <param name="CaseId">The case.</param>
/// <param name="Code">The LOINC code.</param>
/// <param name="Value">The value, with a device's decimals.</param>
/// <param name="Unit">The UCUM unit.</param>
/// <param name="EffectiveAt">When it was taken: after discharge, before today.</param>
/// <param name="Source"><c>device</c> or <c>manual</c>.</param>
internal sealed record DemoReading(Guid CaseId, string Code, decimal Value, string Unit, DateTimeOffset EffectiveAt, string Source);

/// <summary>What the care team does about the alerts an episode raises.</summary>
internal enum EpisodeHandling
{
    /// <summary>Nothing yet: the alert stays open, its task unassigned. The most recent episodes.</summary>
    LeaveOpen,

    /// <summary>The alert is acknowledged and its task assigned to a coordinator.</summary>
    Acknowledge,

    /// <summary>The alert is resolved with a note and its task completed. Episodes that ended days ago.</summary>
    Resolve,
}

/// <summary>A run of readings that crosses a monitoring rule, and so raises an alert.</summary>
/// <param name="RuleId">The rule the readings cross, for example <c>trend.weight-gain</c>.</param>
/// <param name="Code">The LOINC code of the readings.</param>
/// <param name="Start">The first day of the episode.</param>
/// <param name="End">The last day of the episode.</param>
/// <param name="Handling">What the care team does about its alerts.</param>
/// <param name="ResolutionNote">The note of a resolved alert. Synthetic.</param>
internal sealed record DemoEpisode(string RuleId, string Code, DateOnly Start, DateOnly End, EpisodeHandling Handling, string? ResolutionNote = null);

/// <summary>Where a task a coordinator created by hand ends.</summary>
internal enum TaskPlan
{
    /// <summary>Open and unassigned, in the work queue.</summary>
    LeaveOpen,

    /// <summary>Assigned to a coordinator, still open.</summary>
    Assign,

    /// <summary>Started and completed by the generator's identity.</summary>
    Complete,
}

/// <summary>A task a coordinator creates by hand. Its title and description are synthetic and carry no clinical detail.</summary>
/// <param name="Title">The title.</param>
/// <param name="Description">What to do.</param>
/// <param name="Priority"><c>low</c>, <c>medium</c>, <c>high</c> or <c>urgent</c>.</param>
/// <param name="Plan">Where it ends.</param>
internal sealed record DemoTask(string Title, string Description, string Priority, TaskPlan Plan);

/// <summary>An appointment a coordinator proposes and books.</summary>
/// <param name="Type"><c>followUp</c>, <c>labWork</c> or <c>specialist</c>.</param>
/// <param name="ScheduledAt">When it starts: after today, within the API's 365 days.</param>
/// <param name="DurationMinutes">How long it takes.</param>
/// <param name="Location">Where: a synthetic clinic.</param>
/// <param name="MilestoneCode">The appointment milestone it fulfils, if any.</param>
internal sealed record DemoAppointment(string Type, DateTimeOffset ScheduledAt, int DurationMinutes, string Location, string? MilestoneCode);

/// <summary>The status a case ends in.</summary>
internal enum CaseEnd
{
    /// <summary>Still in follow-up.</summary>
    Active,

    /// <summary>Paused, with a reason.</summary>
    OnHold,

    /// <summary>The patient was readmitted; the plan is canceled.</summary>
    Readmitted,

    /// <summary>Closed with an outcome; the plan is canceled.</summary>
    Closed,
}

/// <summary>Where a case ends, and why.</summary>
/// <param name="Status">The status.</param>
/// <param name="HoldReason">Why follow-up is paused, for <see cref="CaseEnd.OnHold"/>. Synthetic.</param>
/// <param name="ClosedOutcome">The API's outcome of a closed case, for example <c>goalsMet</c>.</param>
internal sealed record DemoOutcome(CaseEnd Status, string? HoldReason = null, string? ClosedOutcome = null)
{
    /// <summary>A case still in follow-up.</summary>
    public static readonly DemoOutcome Active = new(CaseEnd.Active);

    /// <summary>Gets a value indicating whether the case keeps an active care plan.</summary>
    public bool KeepsActivePlan => Status is CaseEnd.Active or CaseEnd.OnHold;
}
