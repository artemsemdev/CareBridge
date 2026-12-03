using System.Globalization;
using Monitoring.Domain.Rules;

namespace Monitoring.Domain.Alerts;

/// <summary>
/// How a missed care-plan milestone is presented as an alert (#71): its severity, title and description, from what
/// care-management's <c>milestone-missed</c> carries (the milestone's code within its template, its due date and when it
/// was marked missed). Care-management decides that a milestone is missed (its milestone scheduler, after the grace
/// period); monitoring only decides how urgent that is and how it reads in the triage queue.
/// </summary>
/// <remarks>
/// <para>
/// <b>Severity: always <see cref="Severity.High"/>.</b> It is the v0.6 care-gap engine's severity for every missed
/// milestone (its milestone scan, deleted with the legacy care plan service in #217), and it fits what a missed
/// milestone is: follow-up that did not happen days after it was due (the grace period), which a coordinator should act
/// on today, ahead of the medium readings. It is not <see cref="Severity.Critical"/>, which escalates when nobody
/// acknowledges it within minutes: that is for a reading that says the patient may be deteriorating now. The severity
/// does not depend on the kind of milestone, because the event does not carry the kind; grading by kind would need a
/// projection of <c>care-plan-activated</c>, which the context keeps out until a rule needs it.
/// </para>
/// <para>
/// <b>No PHI.</b> The title and description name the milestone's code (for example <c>follow-up-call-48h</c>, a step of a
/// care plan template) and dates, never the patient. The template's free-text milestone title stays in care-management.
/// </para>
/// </remarks>
public static class MissedMilestoneAlertPolicy
{
    /// <summary>The severity of every missed-milestone alert.</summary>
    public const Severity Severity = Rules.Severity.High;

    /// <summary>The title's prefix, followed by the milestone's code.</summary>
    public const string TitlePrefix = "Missed care-plan milestone";

    /// <summary>Gets the alert's title: <c>Missed care-plan milestone: follow-up-call-48h</c>.</summary>
    /// <param name="milestoneCode">The milestone's code within its template.</param>
    /// <returns>A title of at most <see cref="Alert.MaxTitleLength"/> characters; the prefix alone for a blank code.</returns>
    public static string Title(string? milestoneCode)
    {
        var code = milestoneCode?.Trim();
        var title = string.IsNullOrEmpty(code) ? TitlePrefix : $"{TitlePrefix}: {code}";
        return title.Length <= Alert.MaxTitleLength ? title : title[..Alert.MaxTitleLength];
    }

    /// <summary>
    /// Gets the alert's description: <c>Milestone follow-up-call-48h was due on 2026-12-01 and was neither completed nor
    /// skipped within its grace period. Care management marked it missed on 2026-12-04 at 06:00 UTC.</c>
    /// </summary>
    /// <param name="milestoneCode">The milestone's code within its template.</param>
    /// <param name="dueOn">The calendar date it was due (UTC).</param>
    /// <param name="missedAt">When care-management marked it missed.</param>
    /// <returns>A description of at most <see cref="Alert.MaxDescriptionLength"/> characters.</returns>
    public static string Description(string? milestoneCode, DateOnly dueOn, DateTimeOffset missedAt)
    {
        var code = milestoneCode?.Trim();
        var milestone = string.IsNullOrEmpty(code) ? "The milestone" : $"Milestone {code}";
        var description = string.Create(
            CultureInfo.InvariantCulture,
            $"{milestone} was due on {dueOn:yyyy-MM-dd} and was neither completed nor skipped within its grace period. "
            + $"Care management marked it missed on {missedAt.UtcDateTime:yyyy-MM-dd} at {missedAt.UtcDateTime:HH:mm} UTC.");
        return description.Length <= Alert.MaxDescriptionLength ? description : description[..Alert.MaxDescriptionLength];
    }
}
