using Notifications.Domain.Routing;
using Notifications.Domain.Tests.Support;
using static Notifications.Domain.Tests.Support.Synthetic;

namespace Notifications.Domain.Tests.Routing;

public sealed class RoutingPolicyTests
{
    [Theory]
    [InlineData(Severity.Critical)]
    [InlineData(Severity.High)]
    public void AlertRaised_CriticalOrHigh_GoesToTheCoordinator_InAppAndByEmail(Severity severity)
    {
        var deliveries = DefaultPolicy().Route(Raised(severity));

        deliveries.ShouldBe(
        [
            new RoutedDelivery(Cora, NotificationChannel.InApp, null),
            new RoutedDelivery(Cora, NotificationChannel.Email, "cora@example.com"),
        ]);
    }

    [Theory]
    [InlineData(Severity.Medium)]
    [InlineData(Severity.Low)]
    public void AlertRaised_MediumOrLow_GoesToTheCoordinator_InAppOnly(Severity severity)
    {
        var deliveries = DefaultPolicy().Route(Raised(severity));

        deliveries.ShouldBe([new RoutedDelivery(Cora, NotificationChannel.InApp, null)]);
    }

    [Fact]
    public void AlertEscalated_GoesToTheClinicianAndTheOpsManager_InAppAndByEmail_NotToTheCoordinator()
    {
        var deliveries = DefaultPolicy().Route(Escalated());

        deliveries.ShouldBe(
        [
            new RoutedDelivery(DrLee, NotificationChannel.InApp, null),
            new RoutedDelivery(DrLee, NotificationChannel.Email, "dr.lee@example.com"),
            new RoutedDelivery(Omar, NotificationChannel.InApp, null),
            new RoutedDelivery(Omar, NotificationChannel.Email, "omar@example.com"),
        ]);
    }

    [Theory]
    [InlineData(MissedAppointmentReasons.NoShow)]
    [InlineData(MissedAppointmentReasons.NotCompleted)]
    public void AppointmentMissed_GoesToTheCoordinator_InAppOnly(string reasonCode)
    {
        var deliveries = DefaultPolicy().Route(Missed(reasonCode));

        deliveries.ShouldBe([new RoutedDelivery(Cora, NotificationChannel.InApp, null)]);
    }

    [Fact]
    public void AppointmentRule_MatchesEveryMissedAppointment_AndNoAlert()
    {
        var rule = DefaultRules[3];

        rule.Matches(Missed()).ShouldBeTrue();
        rule.Matches(Missed() with { AppointmentType = AppointmentType.Specialist }).ShouldBeTrue();
        rule.Matches(Raised(Severity.Critical)).ShouldBeFalse();
        DefaultRules[0].Matches(Missed()).ShouldBeFalse();
    }

    [Fact]
    public void Create_WithAnAppointmentRuleThatNamesSeverities_IsRefused()
    {
        var rule = new RoutingRule(NotificationKind.AppointmentMissed, Severities(Severity.High), Set("CareCoordinator"), Channels(NotificationChannel.InApp));

        RoutingPolicy.Create([rule], Personas).ShouldFailOn("routing").Problem
            .ShouldContain("Rule 0 is about appointment-missed, which has no severity: it takes no severities.");
    }

    [Fact]
    public void Auditor_IsNeverNotified_ByTheDefaults()
    {
        var policy = DefaultPolicy();

        foreach (var severity in Enum.GetValues<Severity>())
        {
            policy.Route(Raised(severity)).ShouldNotContain(delivery => delivery.RecipientKey == Ava);
        }

        policy.Route(Escalated()).ShouldNotContain(delivery => delivery.RecipientKey == Ava);
        policy.Route(Missed()).ShouldNotContain(delivery => delivery.RecipientKey == Ava);
    }

    [Fact]
    public void OverlappingRules_DeliverOncePerRecipientAndChannel()
    {
        var rules = new[]
        {
            new RoutingRule(NotificationKind.AlertRaised, Severities(Severity.Critical), Set("CareCoordinator"), Channels(NotificationChannel.InApp, NotificationChannel.Email)),
            new RoutingRule(NotificationKind.AlertRaised, Severities(Severity.Critical, Severity.High), Set("CareCoordinator", "Clinician"), Channels(NotificationChannel.InApp)),
        };
        var policy = RoutingPolicy.Create(rules, Personas).ShouldSucceed();

        var deliveries = policy.Route(Raised(Severity.Critical));

        deliveries.ShouldBe(
        [
            new RoutedDelivery(Cora, NotificationChannel.InApp, null),
            new RoutedDelivery(Cora, NotificationChannel.Email, "cora@example.com"),
            new RoutedDelivery(DrLee, NotificationChannel.InApp, null),
        ]);
    }

    [Fact]
    public void NoMatchingRule_RoutesNothing()
    {
        var rules = new[] { new RoutingRule(NotificationKind.AlertRaised, Severities(Severity.Critical), Set("CareCoordinator"), Channels(NotificationChannel.InApp)) };
        var policy = RoutingPolicy.Create(rules, Personas).ShouldSucceed();

        policy.Route(Raised(Severity.Low)).ShouldBeEmpty();
        policy.Route(Escalated()).ShouldBeEmpty();
    }

    [Fact]
    public void Create_WithoutRulesOrRecipients_ListsBothProblems()
    {
        var error = RoutingPolicy.Create([], []).ShouldFailOn("routing");

        error.Problem.ShouldContain("There is no routing rule.");
        error.Problem.ShouldContain("There is no recipient.");
    }

    [Fact]
    public void Create_WithAnEmptyRule_ListsEveryMissingPart()
    {
        var rule = new RoutingRule(NotificationKind.AlertRaised, Severities(), Set(), Channels());

        var error = RoutingPolicy.Create([rule], Personas).ShouldFailOn("routing");

        error.Problem.ShouldContain("Rule 0 needs at least one known severity.");
        error.Problem.ShouldContain("Rule 0 needs at least one known channel.");
        error.Problem.ShouldContain("Rule 0 needs at least one role, and no blank role.");
    }

    [Fact]
    public void Create_WithUnknownEnumValues_IsRefused()
    {
        var rule = new RoutingRule((NotificationKind)42, Severities((Severity)42), Set("CareCoordinator"), Channels((NotificationChannel)42));

        var error = RoutingPolicy.Create([rule], Personas).ShouldFailOn("routing");

        error.Problem.ShouldContain("Rule 0 has an unknown kind.");
        error.Problem.ShouldContain("Rule 0 needs at least one known severity.");
        error.Problem.ShouldContain("Rule 0 needs at least one known channel.");
    }

    [Fact]
    public void Create_WithARoleNobodyHas_IsRefused()
    {
        var rule = new RoutingRule(NotificationKind.AlertRaised, Severities(Severity.High), Set("Pharmacist"), Channels(NotificationChannel.InApp));

        RoutingPolicy.Create([rule], Personas).ShouldFailOn("routing").Problem.ShouldContain("names the role Pharmacist, which no recipient has");
    }

    [Theory]
    [InlineData("")]
    [InlineData(" synthetic-persona-cora")]
    public void Create_WithABadUserKey_IsRefused(string key)
    {
        Recipient[] recipients = [new(key, "cora@example.com", Set("CareCoordinator"))];

        RoutingPolicy.Create(DefaultRules.Take(1), recipients).ShouldFailOn("routing").Problem.ShouldContain("Recipient 0 needs a user key");
    }

    [Fact]
    public void Create_WithATooLongUserKey_IsRefused()
    {
        Recipient[] recipients = [new(new string('k', RoutingPolicy.MaxUserKeyLength + 1), "cora@example.com", Set("CareCoordinator"))];

        RoutingPolicy.Create(DefaultRules.Take(1), recipients).ShouldFailOn("routing").Problem.ShouldContain("Recipient 0 needs a user key");
    }

    [Fact]
    public void Create_WithADuplicateUserKey_IsRefused()
    {
        Recipient[] recipients = [.. Personas, new(Cora, "cora.two@example.com", Set("CareCoordinator"))];

        RoutingPolicy.Create(DefaultRules, recipients).ShouldFailOn("routing").Problem.ShouldContain("Recipient 4 has the same user key as an earlier recipient.");
    }

    [Fact]
    public void Create_WithARecipientWithoutRoles_IsRefused()
    {
        Recipient[] recipients = [.. Personas, new("synthetic-persona-nobody", null, Set())];

        RoutingPolicy.Create(DefaultRules, recipients).ShouldFailOn("routing").Problem.ShouldContain("Recipient 4 needs at least one role");
    }

    [Theory]
    [InlineData("not-an-address")]
    [InlineData("Cora <cora@example.com>")]
    public void Create_WithAnAddressThatIsNotPlain_IsRefused(string address)
    {
        Recipient[] recipients = [new(Cora, address, Set("CareCoordinator"))];

        RoutingPolicy.Create(DefaultRules.Take(2), recipients).ShouldFailOn("routing").Problem.ShouldContain("Recipient 0 has an e-mail address that is not a plain address");
    }

    [Fact]
    public void Create_WithARecipientAnEmailRuleAddressesButNoAddress_IsRefused()
    {
        Recipient[] recipients = [new(Cora, null, Set("CareCoordinator"))];

        RoutingPolicy.Create(DefaultRules.Take(1), recipients).ShouldFailOn("routing").Problem
            .ShouldContain("Recipient 0 has a role that a rule sends e-mail to, but no e-mail address.");
    }

    [Fact]
    public void Create_WithARecipientWithoutAddress_IsFine_WhenNoEmailRuleAddressesThem()
    {
        Recipient[] recipients = [new(Cora, null, Set("CareCoordinator"))];

        var policy = RoutingPolicy.Create(DefaultRules.Skip(1).Take(1), recipients).ShouldSucceed();

        policy.Route(Raised(Severity.Low)).ShouldBe([new RoutedDelivery(Cora, NotificationChannel.InApp, null)]);
        policy.Rules.Count.ShouldBe(1);
        policy.Recipients.Count.ShouldBe(1);
    }

    [Fact]
    public void Route_OfNull_Throws() =>
        Should.Throw<ArgumentNullException>(() => DefaultPolicy().Route(null!));

    [Fact]
    public void TemplateCode_IsKebabCase_ForEveryKind()
    {
        NotificationKind.AlertRaised.TemplateCode().ShouldBe("alert-raised");
        NotificationKind.AlertEscalated.TemplateCode().ShouldBe("alert-escalated");
        NotificationKind.AppointmentMissed.TemplateCode().ShouldBe("appointment-missed");
        Should.Throw<ArgumentOutOfRangeException>(() => ((NotificationKind)42).TemplateCode());
    }

    [Fact]
    public void IsAboutAlert_IsTrue_ForTheAlertKindsOnly()
    {
        NotificationKind.AlertRaised.IsAboutAlert().ShouldBeTrue();
        NotificationKind.AlertEscalated.IsAboutAlert().ShouldBeTrue();
        NotificationKind.AppointmentMissed.IsAboutAlert().ShouldBeFalse();
    }

    [Theory]
    [InlineData("no-show", true)]
    [InlineData("not-completed", true)]
    [InlineData("rescheduled2", true)]
    [InlineData("", false)]
    [InlineData("No-show", false)]
    [InlineData("no show", false)]
    [InlineData("-no-show", false)]
    [InlineData("no-show-", false)]
    [InlineData("no--show", false)]
    [InlineData("2nd-try", false)]
    [InlineData("abcdefghijklmnopqrstuvwxyzabcdefg", false)]
    public void MissedAppointmentReasons_AcceptWellFormedCodesOnly(string code, bool wellFormed) =>
        MissedAppointmentReasons.IsWellFormed(code).ShouldBe(wellFormed);

    [Fact]
    public void RoutingRule_Matches_ByKindAndSeverity()
    {
        var rule = DefaultRules[0];

        rule.Matches(Raised(Severity.Critical)).ShouldBeTrue();
        rule.Matches(Raised(Severity.Low)).ShouldBeFalse();
        rule.Matches(Escalated()).ShouldBeFalse();
        Should.Throw<ArgumentNullException>(() => rule.Matches(null!));
    }
}
