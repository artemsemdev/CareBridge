using System.Collections.Frozen;
using System.Globalization;
using Notifications.Domain.Common;
using Notifications.Domain.Delivery;
using Notifications.Domain.Routing;
using Scriban;
using Scriban.Runtime;
using Scriban.Syntax;

namespace Notifications.Api.Infrastructure.Templates;

/// <summary>The parts of a notification that have a template of their own.</summary>
public enum TemplatePart
{
    /// <summary>The subject: the e-mail's subject and the in-app title. One line.</summary>
    Subject,

    /// <summary>The short text of the in-app inbox.</summary>
    InApp,

    /// <summary>The plain-text body of the e-mail, with the absolute link to the SPA.</summary>
    Email,
}

/// <summary>
/// The notification templates: Scriban text templates, one per kind and part (subject, in-app text, e-mail body),
/// embedded from <c>Infrastructure/Templates/Definitions/{template-code}.{part}.sbn-txt</c>, parsed and checked once at
/// start-up, rendered for each notification.
/// </summary>
/// <remarks>
/// <para>
/// <b>Why Scriban.</b> The templates are plain text with a few fields, written by people who should not need C#: a
/// Scriban template is a text file, parsed at run time without a compiler, rendered in a sandbox (no .NET member access,
/// no file system, no includes without a loader), and its syntax tree can be inspected. That last point is the PHI guard:
/// Razor templates compile to C#, which can reach anything in the model's assembly, and could only be checked by
/// reviewing them.
/// </para>
/// <para>
/// <b>PHI guard.</b> A template sees only the fields its kind allows (<see cref="AllowedVariablesOf"/>): for an alert, the
/// kind, the alert and case ids, the severity, the alert type, the rule code, the time and the link; for a missed
/// appointment, the kind, the appointment and case ids, the appointment type, the scheduled time, the reason, the time
/// and the link. The events carry nothing more (no reading, name, location or note), and the model is built from them
/// field by field. On top of that, every global variable a template names is checked against its kind's allow-list when
/// the templates load: a template that names anything else (a <c>patient_name</c>, an observation <c>value</c>, a
/// <c>note</c>, or another kind's field) stops the host at start-up and fails the template tests, instead of rendering an
/// empty string. Rendering is strict as well (<see cref="TemplateContext.StrictVariables"/>).
/// </para>
/// </remarks>
public sealed class NotificationTemplates
{
    /// <summary>The prefix of the embedded templates' resource names (the project's EmbeddedResource LogicalName).</summary>
    public const string ResourcePrefix = "Notifications.Templates.";

    /// <summary>The extension of a template file.</summary>
    public const string Extension = ".sbn-txt";

    /// <summary>
    /// The only global names an alert's template may use: the model's fields, and Scriban's <c>string</c> functions for
    /// formatting. No other variable, object or function is reachable.
    /// </summary>
    public static readonly FrozenSet<string> AlertVariables = FrozenSet.Create(
        StringComparer.Ordinal,
        "kind",
        "alert_id",
        "case_id",
        "severity",
        "alert_type",
        "rule_code",
        "occurred_at",
        "link",
        "string");

    /// <summary>
    /// The only global names a missed appointment's template may use: the model's fields (never the appointment's
    /// location, which is free text and stays in coordination), and Scriban's <c>string</c> functions.
    /// </summary>
    public static readonly FrozenSet<string> AppointmentVariables = FrozenSet.Create(
        StringComparer.Ordinal,
        "kind",
        "appointment_id",
        "case_id",
        "appointment_type",
        "scheduled_at",
        "reason",
        "occurred_at",
        "link",
        "string");

    /// <summary>Every name some template may use: the union of the kinds' allow-lists.</summary>
    public static readonly FrozenSet<string> AllowedVariables = AlertVariables.Union(AppointmentVariables).ToFrozenSet(StringComparer.Ordinal);

    private readonly FrozenDictionary<(NotificationKind Kind, TemplatePart Part), Template> _templates;

    private NotificationTemplates(FrozenDictionary<(NotificationKind Kind, TemplatePart Part), Template> templates)
    {
        _templates = templates;
    }

    /// <summary>Loads and checks the templates embedded in this assembly.</summary>
    /// <returns>The templates.</returns>
    /// <exception cref="InvalidOperationException">A template is missing, does not parse, or names a field outside <see cref="AllowedVariables"/>.</exception>
    public static NotificationTemplates LoadEmbedded()
    {
        var assembly = typeof(NotificationTemplates).Assembly;
        var sources = new Dictionary<string, string>(StringComparer.Ordinal);
        foreach (var resource in assembly.GetManifestResourceNames().Where(name => name.StartsWith(ResourcePrefix, StringComparison.Ordinal)))
        {
            using var stream = assembly.GetManifestResourceStream(resource)!;
            using var reader = new StreamReader(stream);
            sources[resource[ResourcePrefix.Length..]] = reader.ReadToEnd();
        }

        return Load(sources);
    }

    /// <summary>Loads and checks templates from their file names and texts; every problem is listed in the exception.</summary>
    /// <param name="sources">The templates by file name, for example <c>alert-raised.subject.sbn-txt</c>.</param>
    /// <returns>The templates.</returns>
    /// <exception cref="InvalidOperationException">A template is missing, unknown, does not parse, or names a field outside <see cref="AllowedVariables"/>.</exception>
    public static NotificationTemplates Load(IReadOnlyDictionary<string, string> sources)
    {
        ArgumentNullException.ThrowIfNull(sources);

        var problems = new List<string>();
        var templates = new Dictionary<(NotificationKind, TemplatePart), Template>();
        foreach (var kind in Enum.GetValues<NotificationKind>())
        {
            foreach (var part in Enum.GetValues<TemplatePart>())
            {
                var fileName = FileName(kind, part);
                if (!sources.TryGetValue(fileName, out var text))
                {
                    problems.Add($"{fileName}: the template is missing.");
                    continue;
                }

                var template = Template.Parse(text, fileName);
                if (template.HasErrors)
                {
                    problems.AddRange(template.Messages.Select(message => $"{fileName}: {message}"));
                    continue;
                }

                var allowed = AllowedVariablesOf(kind);
                var forbidden = GlobalNames(template.Page!).Where(name => !allowed.Contains(name)).Distinct(StringComparer.Ordinal).ToList();
                if (forbidden.Count > 0)
                {
                    problems.Add(
                        $"{fileName}: names {string.Join(", ", forbidden)}, which a notification template may not use. "
                        + $"Only {string.Join(", ", allowed.Order(StringComparer.Ordinal))} are allowed: notifications carry no PHI.");
                    continue;
                }

                templates[(kind, part)] = template;
            }
        }

        var known = Enum.GetValues<NotificationKind>().SelectMany(kind => Enum.GetValues<TemplatePart>().Select(part => FileName(kind, part))).ToHashSet(StringComparer.Ordinal);
        problems.AddRange(sources.Keys.Where(name => !known.Contains(name)).Order(StringComparer.Ordinal).Select(name => $"{name}: no notification kind and part has this name."));

        if (problems.Count > 0)
        {
            throw new InvalidOperationException("The notification templates are not valid: " + string.Join(" ", problems));
        }

        return new NotificationTemplates(templates.ToFrozenDictionary());
    }

    /// <summary>The file name of a template: <c>{template-code}.{subject|in-app|email}.sbn-txt</c>.</summary>
    /// <param name="kind">The notification kind.</param>
    /// <param name="part">The part.</param>
    /// <returns>The file name.</returns>
    public static string FileName(NotificationKind kind, TemplatePart part) => $"{kind.TemplateCode()}.{PartName(part)}{Extension}";

    /// <summary>The names a template of a kind may use.</summary>
    /// <param name="kind">The kind.</param>
    /// <returns><see cref="AlertVariables"/> or <see cref="AppointmentVariables"/>.</returns>
    public static FrozenSet<string> AllowedVariablesOf(NotificationKind kind) => kind.IsAboutAlert() ? AlertVariables : AppointmentVariables;

    /// <summary>
    /// The link to the SPA a notification points to: for an alert, the case's alerts (<c>/alerts?caseId=...</c>); for a
    /// missed appointment, the Appointments tab of the case (<c>/cases/{id}?tab=appointments</c>).
    /// </summary>
    /// <param name="trigger">The alert or appointment.</param>
    /// <returns>A site-relative path.</returns>
    public static string LinkOf(NotificationTrigger trigger)
    {
        ArgumentNullException.ThrowIfNull(trigger);
        var caseId = trigger.CaseId.ToString("D", CultureInfo.InvariantCulture);
        return trigger is AppointmentMissedTrigger ? $"/cases/{caseId}?tab=appointments" : $"/alerts?caseId={caseId}";
    }

    /// <summary>Renders the content of one notification: the subject, the channel's text, and the relative link.</summary>
    /// <param name="trigger">The alert or missed appointment the notification is about.</param>
    /// <param name="channel">The channel: the in-app text or the e-mail body.</param>
    /// <param name="spaBaseUrl">The SPA's address, for the absolute link in an e-mail.</param>
    /// <returns>The content, or a validation error when a rendered part does not fit (too long, or a subject on several lines).</returns>
    public Result<NotificationContent> Render(NotificationTrigger trigger, NotificationChannel channel, Uri spaBaseUrl)
    {
        ArgumentNullException.ThrowIfNull(trigger);
        ArgumentNullException.ThrowIfNull(spaBaseUrl);

        var link = LinkOf(trigger);
        var model = Model(trigger, new Uri(spaBaseUrl, link));
        var subject = RenderPart(trigger.Kind, TemplatePart.Subject, model);
        var body = RenderPart(trigger.Kind, channel == NotificationChannel.Email ? TemplatePart.Email : TemplatePart.InApp, model);
        return NotificationContent.Create(subject, body, link);
    }

    private string RenderPart(NotificationKind kind, TemplatePart part, ScriptObject model)
    {
        var context = new TemplateContext
        {
            StrictVariables = true,
            LoopLimit = 100,
            RecursiveLimit = 10,
            LimitToString = NotificationContent.MaxBodyLength * 2,
        };
        context.PushGlobal(model);
        return _templates[(kind, part)].Render(context);
    }

    /// <summary>The model: only the allow-listed fields of the trigger's kind, as display strings.</summary>
    private static ScriptObject Model(NotificationTrigger trigger, Uri absoluteLink)
    {
        var model = new ScriptObject(StringComparer.Ordinal)
        {
            ["case_id"] = trigger.CaseId.ToString("D", CultureInfo.InvariantCulture),
            ["occurred_at"] = Time(trigger.OccurredAt),
            ["link"] = absoluteLink.AbsoluteUri,
        };
        switch (trigger)
        {
            case AlertTrigger alert:
                model["kind"] = alert.Kind == NotificationKind.AlertEscalated ? "alert escalated" : "alert raised";
                model["alert_id"] = alert.AlertId.ToString("D", CultureInfo.InvariantCulture);
                model["severity"] = alert.Severity.ToString();
                model["alert_type"] = alert.AlertType switch
                {
                    AlertType.Threshold => "threshold",
                    AlertType.Trend => "trend",
                    AlertType.MissedMilestone => "missed milestone",
                    _ => alert.AlertType.ToString(),
                };
                model["rule_code"] = alert.RuleCode;
                break;
            case AppointmentMissedTrigger missed:
                model["kind"] = "appointment missed";
                model["appointment_id"] = missed.AppointmentId.ToString("D", CultureInfo.InvariantCulture);
                model["appointment_type"] = missed.AppointmentType switch
                {
                    AppointmentType.FollowUp => "follow-up visit",
                    AppointmentType.LabWork => "lab work appointment",
                    AppointmentType.Specialist => "specialist appointment",
                    _ => missed.AppointmentType.ToString(),
                };
                model["scheduled_at"] = Time(missed.ScheduledAt);
                model["reason"] = missed.ReasonCode switch
                {
                    MissedAppointmentReasons.NoShow => "the patient did not come",
                    MissedAppointmentReasons.NotCompleted => "not completed within its grace period",
                    _ => missed.ReasonCode,
                };
                break;
            default:
                throw new ArgumentOutOfRangeException(nameof(trigger), trigger.GetType().Name, "Unknown notification trigger.");
        }

        return model;
    }

    private static string Time(DateTimeOffset instant) =>
        instant.ToUniversalTime().ToString("yyyy-MM-dd HH:mm 'UTC'", CultureInfo.InvariantCulture);

    private static string PartName(TemplatePart part) => part switch
    {
        TemplatePart.Subject => "subject",
        TemplatePart.InApp => "in-app",
        TemplatePart.Email => "email",
        _ => throw new ArgumentOutOfRangeException(nameof(part), part, "Unknown template part."),
    };

    /// <summary>Every global variable a template names, anywhere in its syntax tree.</summary>
    private static IEnumerable<string> GlobalNames(ScriptNode node)
    {
        switch (node)
        {
            case ScriptVariableGlobal global:
                yield return global.Name;
                break;
            case ScriptThisExpression:
                // 'this' is the model itself: reading a member through it would bypass the names checked here.
                yield return "this";
                break;
            case ScriptMemberExpression { Target: { } target }:
                // In string.downcase only the target (string) is a global; the member is a name within it.
                foreach (var name in GlobalNames(target))
                {
                    yield return name;
                }

                yield break;
        }

        for (var index = 0; index < node.ChildrenCount; index++)
        {
            if (node.GetChildren(index) is { } child)
            {
                foreach (var name in GlobalNames(child))
                {
                    yield return name;
                }
            }
        }
    }
}
