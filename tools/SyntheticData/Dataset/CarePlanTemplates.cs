namespace CareBridge.SyntheticData.Dataset;

/// <summary>
/// The care-plan templates intake selects from (care management's embedded catalog, version 1 of each): their codes, the
/// diagnosis prefixes that select them and their milestones with the days after discharge each is due. Literals, because
/// the tool references no context; the tests check them against care management's <c>CarePlanTemplateCatalog</c>. Intake
/// selects the template with the longest matching prefix, else <see cref="General"/>.
/// </summary>
internal static class CarePlanTemplates
{
    /// <summary>Heart failure: weight, blood pressure and heart rate at home.</summary>
    public static readonly CarePlanTemplate HeartFailure = new(
        "heart-failure",
        ["I50", "I11.0", "I13.0", "I13.2"],
        [
            new("follow-up-call-48h", 2, IsAppointment: false),
            new("medication-reconciliation", 3, IsAppointment: false),
            new("daily-weight-monitoring", 3, IsAppointment: false),
            new("symptom-and-diet-education", 5, IsAppointment: false),
            new("cardiology-follow-up", 7, IsAppointment: true),
            new("thirty-day-review", 30, IsAppointment: false),
        ]);

    /// <summary>COPD: oxygen saturation and heart rate from a pulse oximeter.</summary>
    public static readonly CarePlanTemplate Copd = new(
        "copd",
        ["J43", "J44"],
        [
            new("follow-up-call-48h", 2, IsAppointment: false),
            new("inhaler-technique-education", 3, IsAppointment: false),
            new("medication-reconciliation", 3, IsAppointment: false),
            new("pulmonology-follow-up", 7, IsAppointment: true),
            new("pulmonary-rehab-referral", 14, IsAppointment: false),
            new("thirty-day-review", 30, IsAppointment: false),
        ]);

    /// <summary>Aftercare following surgery: temperature and heart rate.</summary>
    public static readonly CarePlanTemplate PostSurgical = new(
        "post-surgical",
        ["Z47.1", "Z48", "T81.4"],
        [
            new("wound-care-education", 1, IsAppointment: false),
            new("follow-up-call-48h", 2, IsAppointment: false),
            new("pain-medication-review", 3, IsAppointment: false),
            new("wound-check", 7, IsAppointment: true),
            new("surgical-follow-up", 14, IsAppointment: true),
            new("thirty-day-review", 30, IsAppointment: false),
        ]);

    /// <summary>Every other diagnosis.</summary>
    public static readonly CarePlanTemplate General = new(
        "general",
        [],
        [
            new("initial-outreach", 2, IsAppointment: false),
            new("first-home-reading", 3, IsAppointment: false),
            new("follow-up-appointment", 7, IsAppointment: true),
            new("care-plan-review", 14, IsAppointment: false),
            new("thirty-day-completion", 30, IsAppointment: false),
        ]);

    /// <summary>Gets every template.</summary>
    public static IReadOnlyList<CarePlanTemplate> All { get; } = [HeartFailure, Copd, PostSurgical, General];

    /// <summary>The template intake selects for a diagnosis: the longest matching prefix, else <see cref="General"/>.</summary>
    /// <param name="diagnosis">The ICD-10-CM code, dotted.</param>
    /// <returns>The template.</returns>
    public static CarePlanTemplate SelectFor(string diagnosis)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(diagnosis);

        return All
            .SelectMany(template => template.DiagnosisPrefixes.Select(prefix => (template, prefix)))
            .Where(candidate => diagnosis.StartsWith(candidate.prefix, StringComparison.OrdinalIgnoreCase))
            .OrderByDescending(candidate => candidate.prefix.Length)
            .Select(candidate => candidate.template)
            .FirstOrDefault() ?? General;
    }
}

/// <summary>A care-plan template.</summary>
/// <param name="Code">The template code.</param>
/// <param name="DiagnosisPrefixes">The ICD-10-CM prefixes that select it.</param>
/// <param name="Milestones">The milestones, in template order.</param>
internal sealed record CarePlanTemplate(string Code, IReadOnlyList<string> DiagnosisPrefixes, IReadOnlyList<TemplateMilestone> Milestones);

/// <summary>A milestone of a template.</summary>
/// <param name="Code">The milestone code.</param>
/// <param name="DueAfterDays">The days after discharge it falls due.</param>
/// <param name="IsAppointment">Whether it is an appointment (kind <c>Appointment</c>), which a booked appointment fulfils.</param>
internal sealed record TemplateMilestone(string Code, int DueAfterDays, bool IsAppointment);
