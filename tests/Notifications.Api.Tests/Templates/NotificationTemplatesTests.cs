using Notifications.Api.Infrastructure.Templates;
using Notifications.Domain.Delivery;
using Notifications.Domain.Routing;

namespace Notifications.Api.Tests.Templates;

/// <summary>
/// The notification templates: every kind renders its subject, in-app text and e-mail body from its allow-listed fields
/// only, and a template that names any other field (the PHI guard), another kind's field included, is refused when the
/// templates load.
/// </summary>
public sealed class NotificationTemplatesTests
{
    private static readonly Uri Spa = new("https://carebridge.example.com");

    private static readonly Guid AlertId = Guid.Parse("019a8f3e-5f10-7c22-8b11-2a4c6e8f0b13");

    private static readonly Guid CaseId = Guid.Parse("019a8f3d-1e2f-7a30-9c4d-5e6f7a8b9c0d");

    private static readonly Guid AppointmentId = Guid.Parse("019a9a12-7d4e-7f63-9a2b-5c7d9e1f3a46");

    private static readonly DateTimeOffset ScheduledAt = new(2026, 11, 30, 14, 0, 0, TimeSpan.Zero);

    private static readonly DateTimeOffset RaisedAt = new(2026, 12, 1, 8, 1, 5, TimeSpan.Zero);

    private static readonly NotificationTemplates Embedded = NotificationTemplates.LoadEmbedded();

    [Fact]
    public void AlertRaised_InApp_RendersTheSubjectTextAndRelativeLink()
    {
        var content = Render(Raised(Severity.Critical), NotificationChannel.InApp);

        content.Subject.ShouldBe($"[CareBridge] Critical alert on case {CaseId}");
        content.Body.ShouldBe(
            $"Critical threshold alert raised for case {CaseId} at 2026-12-01 08:01 UTC. Rule threshold.oxygen-saturation. "
            + "Open the alerts of the case to triage it.");
        content.Link.ShouldBe($"/alerts?caseId={CaseId}");
    }

    [Fact]
    public void AlertRaised_Email_RendersEveryLine_WithTheAbsoluteLink()
    {
        var content = Render(Raised(Severity.High), NotificationChannel.Email);

        content.Subject.ShouldBe($"[CareBridge] High alert on case {CaseId}");
        content.Body.ShouldBe(
            $"""
            A high threshold alert was raised for a case you coordinate.

            Case: {CaseId}
            Alert: {AlertId}
            Severity: High
            Type: threshold
            Rule: threshold.oxygen-saturation
            Raised at: 2026-12-01 08:01 UTC

            Open the alerts of the case in CareBridge: https://carebridge.example.com/alerts?caseId={CaseId}

            This message carries no clinical details. Sign in to CareBridge to see them.
            """.ReplaceLineEndings("\n"));
        content.Link.ShouldBe($"/alerts?caseId={CaseId}", "the stored link stays relative");
    }

    [Fact]
    public void AlertRaised_WithoutARule_LeavesTheRuleOut()
    {
        var trigger = Raised(Severity.High) with { RuleCode = null, AlertType = AlertType.MissedMilestone };

        var email = Render(trigger, NotificationChannel.Email);
        var inApp = Render(trigger, NotificationChannel.InApp);

        email.Body.ShouldNotContain("Rule");
        email.Body.ShouldContain("Type: missed milestone\nRaised at:");
        inApp.Body.ShouldBe($"High missed milestone alert raised for case {CaseId} at 2026-12-01 08:01 UTC. Open the alerts of the case to triage it.");
    }

    [Fact]
    public void AlertEscalated_RendersTheEscalation()
    {
        var trigger = Raised(Severity.Critical) with { Kind = NotificationKind.AlertEscalated, AlertType = AlertType.Trend, OccurredAt = RaisedAt.AddMinutes(15) };

        var inApp = Render(trigger, NotificationChannel.InApp);
        var email = Render(trigger, NotificationChannel.Email);

        inApp.Subject.ShouldBe($"[CareBridge] Escalated: Critical alert on case {CaseId} not acknowledged");
        inApp.Body.ShouldBe(
            $"Escalated: the critical trend alert of case {CaseId} was not acknowledged in time (escalated at 2026-12-01 08:16 UTC). "
            + "Rule threshold.oxygen-saturation.");
        email.Body.ShouldStartWith("A critical trend alert was not acknowledged within its SLA and is escalated to you.");
        email.Body.ShouldContain("Escalated at: 2026-12-01 08:16 UTC");
        email.Body.ShouldContain($"https://carebridge.example.com/alerts?caseId={CaseId}");
    }

    [Fact]
    public void AppointmentMissed_InApp_RendersTheSubjectTextAndTheLinkToTheAppointmentsTab()
    {
        var content = Render(Missed(), NotificationChannel.InApp);

        content.Subject.ShouldBe($"[CareBridge] Missed follow-up visit on case {CaseId}");
        content.Body.ShouldBe(
            $"Follow-up visit scheduled for 2026-11-30 14:00 UTC missed for case {CaseId}: the patient did not come. "
            + "Open the appointments of the case to follow up.");
        content.Link.ShouldBe($"/cases/{CaseId}?tab=appointments");
    }

    [Fact]
    public void AppointmentMissed_Email_RendersEveryLine_WithTheAbsoluteLink()
    {
        var content = Render(Missed() with { AppointmentType = AppointmentType.LabWork }, NotificationChannel.Email);

        content.Subject.ShouldBe($"[CareBridge] Missed lab work appointment on case {CaseId}");
        content.Body.ShouldBe(
            $"""
            A lab work appointment of a case you coordinate was missed: the patient did not come.

            Case: {CaseId}
            Appointment: {AppointmentId}
            Scheduled for: 2026-11-30 14:00 UTC
            Missed at: 2026-11-30 14:20 UTC

            Open the appointments of the case in CareBridge to follow up: https://carebridge.example.com/cases/{CaseId}?tab=appointments

            This message carries no clinical details. Sign in to CareBridge to see them.
            """.ReplaceLineEndings("\n"));
        content.Link.ShouldBe($"/cases/{CaseId}?tab=appointments", "the stored link stays relative");
    }

    [Theory]
    [InlineData(MissedAppointmentReasons.NoShow, "the patient did not come")]
    [InlineData(MissedAppointmentReasons.NotCompleted, "not completed within its grace period")]
    [InlineData("rescheduled-by-clinic", "rescheduled-by-clinic")]
    public void AppointmentMissed_SaysTheReasonInWords_AndAnUnknownReasonAsItsCode(string reasonCode, string said)
    {
        var content = Render(Missed() with { ReasonCode = reasonCode, AppointmentType = AppointmentType.Specialist }, NotificationChannel.InApp);

        content.Body.ShouldBe(
            $"Specialist appointment scheduled for 2026-11-30 14:00 UTC missed for case {CaseId}: {said}. Open the appointments of the case to follow up.");
    }

    [Theory]
    [MemberData(nameof(EveryAppointmentTypeAndChannel))]
    public void EveryAppointmentCombination_Renders_WithinTheLimits(AppointmentType type, NotificationChannel channel)
    {
        var content = Render(Missed() with { AppointmentType = type }, channel);

        content.Subject.Length.ShouldBeLessThanOrEqualTo(NotificationContent.MaxSubjectLength);
        content.Body.Length.ShouldBeLessThanOrEqualTo(NotificationContent.MaxBodyLength);
        content.Subject.ShouldContain(CaseId.ToString());
        content.Body.ShouldContain(CaseId.ToString());
        (content.Subject + content.Body).ShouldNotContain("{{");
    }

    [Theory]
    [InlineData("severity")]
    [InlineData("alert_id")]
    [InlineData("location")]
    [InlineData("patient_name")]
    public void Load_AnAppointmentTemplateThatNamesAFieldOutsideItsKind_IsRefused(string field)
    {
        var sources = EmbeddedSources();
        sources["appointment-missed.in-app.sbn-txt"] += $" {{{{ {field} }}}}";

        var exception = Should.Throw<InvalidOperationException>(() => NotificationTemplates.Load(sources));

        exception.Message.ShouldContain($"appointment-missed.in-app.sbn-txt: names {field}, which a notification template may not use.");
    }

    [Theory]
    [MemberData(nameof(EveryKindSeverityTypeAndChannel))]
    public void EveryCombination_Renders_WithinTheLimits_AndOnlyFromTheAllowedFields(
        NotificationKind kind, Severity severity, AlertType type, NotificationChannel channel)
    {
        var trigger = new AlertTrigger(kind, AlertId, CaseId, severity, type, "trend.weight-gain", RaisedAt);

        var content = Render(trigger, channel);

        content.Subject.Length.ShouldBeLessThanOrEqualTo(NotificationContent.MaxSubjectLength);
        content.Body.Length.ShouldBeLessThanOrEqualTo(NotificationContent.MaxBodyLength);
        content.Subject.ShouldContain(CaseId.ToString());
        content.Body.ShouldContain(CaseId.ToString());
        (content.Subject + content.Body).ShouldNotContain("{{");
    }

    [Theory]
    [InlineData("patient_name")]
    [InlineData("value")]
    [InlineData("note")]
    [InlineData("reading")]
    [InlineData("email_address")]
    public void Load_ATemplateThatNamesAForbiddenField_IsRefused(string field)
    {
        var sources = EmbeddedSources();
        sources["alert-raised.email.sbn-txt"] += $"\nPatient detail: {{{{ {field} }}}}\n";

        var exception = Should.Throw<InvalidOperationException>(() => NotificationTemplates.Load(sources));

        exception.Message.ShouldContain($"alert-raised.email.sbn-txt: names {field}, which a notification template may not use.");
        exception.Message.ShouldContain("notifications carry no PHI");
    }

    [Theory]
    [InlineData("{{ this.patient_name }}", "this")]
    [InlineData("{{ patient.name | string.upcase }}", "patient")]
    [InlineData("{{ for reading in readings }}{{ reading }}{{ end }}", "readings")]
    [InlineData("{{ x = note }}{{ x }}", "note")]
    [InlineData("{{ if diagnosis }}!{{ end }}", "diagnosis")]
    public void Load_AForbiddenFieldAnywhereInTheSyntaxTree_IsRefused(string fragment, string field)
    {
        var sources = EmbeddedSources();
        sources["alert-escalated.in-app.sbn-txt"] = "Escalated. " + fragment;

        var message = Should.Throw<InvalidOperationException>(() => NotificationTemplates.Load(sources)).Message;

        message.ShouldContain("alert-escalated.in-app.sbn-txt: names ");
        message.ShouldContain(field);
    }

    [Fact]
    public void Load_AMissingAnUnknownAndABrokenTemplate_ListsEveryProblem()
    {
        var sources = EmbeddedSources();
        sources.Remove("alert-raised.subject.sbn-txt");
        sources["alert-resolved.subject.sbn-txt"] = "Resolved";
        sources["alert-escalated.email.sbn-txt"] = "{{ if severity }} never closed";

        var message = Should.Throw<InvalidOperationException>(() => NotificationTemplates.Load(sources)).Message;

        message.ShouldContain("alert-raised.subject.sbn-txt: the template is missing.");
        message.ShouldContain("alert-resolved.subject.sbn-txt: no notification kind and part has this name.");
        message.ShouldContain("alert-escalated.email.sbn-txt:");
    }

    [Fact]
    public void EmbeddedTemplates_AreNineFiles_OneForEveryKindAndPart()
    {
        var names = EmbeddedSources().Keys.Order(StringComparer.Ordinal).ToList();

        names.ShouldBe(
        [
            "alert-escalated.email.sbn-txt",
            "alert-escalated.in-app.sbn-txt",
            "alert-escalated.subject.sbn-txt",
            "alert-raised.email.sbn-txt",
            "alert-raised.in-app.sbn-txt",
            "alert-raised.subject.sbn-txt",
            "appointment-missed.email.sbn-txt",
            "appointment-missed.in-app.sbn-txt",
            "appointment-missed.subject.sbn-txt",
        ]);
        NotificationTemplates.AlertVariables.Order(StringComparer.Ordinal).ShouldBe(
            ["alert_id", "alert_type", "case_id", "kind", "link", "occurred_at", "rule_code", "severity", "string"]);
        NotificationTemplates.AppointmentVariables.Order(StringComparer.Ordinal).ShouldBe(
            ["appointment_id", "appointment_type", "case_id", "kind", "link", "occurred_at", "reason", "scheduled_at", "string"]);
        NotificationTemplates.AllowedVariablesOf(NotificationKind.AlertEscalated).ShouldBeSameAs(NotificationTemplates.AlertVariables);
        NotificationTemplates.AllowedVariablesOf(NotificationKind.AppointmentMissed).ShouldBeSameAs(NotificationTemplates.AppointmentVariables);
        NotificationTemplates.AllowedVariables.Count.ShouldBe(13);
    }

    [Fact]
    public void Render_ASubjectThatWouldNotFit_IsAValidationError()
    {
        var sources = EmbeddedSources();
        sources["alert-raised.subject.sbn-txt"] = "{{ case_id }}\n{{ case_id }}";
        var templates = NotificationTemplates.Load(sources);

        var result = templates.Render(Raised(Severity.Low), NotificationChannel.InApp, Spa);

        result.Error.ShouldBeOfType<Domain.Common.DomainError.ValidationFailed>().Field.ShouldBe("subject");
    }

    [Fact]
    public void FileName_AndLink_FollowTheConventions()
    {
        NotificationTemplates.FileName(NotificationKind.AlertRaised, TemplatePart.InApp).ShouldBe("alert-raised.in-app.sbn-txt");
        NotificationTemplates.FileName(NotificationKind.AppointmentMissed, TemplatePart.Email).ShouldBe("appointment-missed.email.sbn-txt");
        NotificationTemplates.LinkOf(Raised(Severity.Low)).ShouldBe($"/alerts?caseId={CaseId}");
        NotificationTemplates.LinkOf(Missed()).ShouldBe($"/cases/{CaseId}?tab=appointments");
        Should.Throw<ArgumentOutOfRangeException>(() => NotificationTemplates.FileName(NotificationKind.AlertRaised, (TemplatePart)42));
    }

    public static TheoryData<NotificationKind, Severity, AlertType, NotificationChannel> EveryKindSeverityTypeAndChannel()
    {
        var data = new TheoryData<NotificationKind, Severity, AlertType, NotificationChannel>();
        foreach (var kind in Enum.GetValues<NotificationKind>().Where(kind => kind.IsAboutAlert()))
        {
            foreach (var severity in Enum.GetValues<Severity>())
            {
                foreach (var type in Enum.GetValues<AlertType>())
                {
                    foreach (var channel in Enum.GetValues<NotificationChannel>())
                    {
                        data.Add(kind, severity, type, channel);
                    }
                }
            }
        }

        return data;
    }

    public static TheoryData<AppointmentType, NotificationChannel> EveryAppointmentTypeAndChannel()
    {
        var data = new TheoryData<AppointmentType, NotificationChannel>();
        foreach (var type in Enum.GetValues<AppointmentType>())
        {
            foreach (var channel in Enum.GetValues<NotificationChannel>())
            {
                data.Add(type, channel);
            }
        }

        return data;
    }

    private static AlertTrigger Raised(Severity severity) =>
        new(NotificationKind.AlertRaised, AlertId, CaseId, severity, AlertType.Threshold, "threshold.oxygen-saturation", RaisedAt);

    private static AppointmentMissedTrigger Missed() =>
        new(AppointmentId, CaseId, AppointmentType.FollowUp, ScheduledAt, MissedAppointmentReasons.NoShow, ScheduledAt.AddMinutes(20));

    private static NotificationContent Render(NotificationTrigger trigger, NotificationChannel channel) =>
        Embedded.Render(trigger, channel, Spa).Value.ShouldBeOfType<NotificationContent>();

    private static Dictionary<string, string> EmbeddedSources()
    {
        var assembly = typeof(NotificationTemplates).Assembly;
        var sources = new Dictionary<string, string>(StringComparer.Ordinal);
        foreach (var resource in assembly.GetManifestResourceNames().Where(name => name.StartsWith(NotificationTemplates.ResourcePrefix, StringComparison.Ordinal)))
        {
            using var reader = new StreamReader(assembly.GetManifestResourceStream(resource)!);
            sources[resource[NotificationTemplates.ResourcePrefix.Length..]] = reader.ReadToEnd();
        }

        return sources;
    }
}
