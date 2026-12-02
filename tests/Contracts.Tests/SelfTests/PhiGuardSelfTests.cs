using Contracts.Tests.Phi;

namespace Contracts.Tests.SelfTests;

/// <summary>
/// Proves that the PHI guard works: the same <see cref="PhiGuard.Inspect"/> call that
/// <see cref="EventContractTests.Event_CarriesNoPhi"/> makes must report every leaking property of the
/// <c>PatientContacted</c> fixture and accept the clean <c>CaseReviewed</c> fixture.
/// </summary>
public sealed class PhiGuardSelfTests
{
    private const string LeakingEvent = "carebridge.fixture.patient-contacted.v1";
    private const string CleanEvent = "carebridge.fixture.case-reviewed.v1";

    [Theory]
    [InlineData("$.patientName", "'Name'")]
    [InlineData("$.email", "'Email'")]
    [InlineData("$.dateOfBirth", "'Birth'")]
    [InlineData("$.notes", "'Notes'")]
    [InlineData("$.outcome", "free-text string")]
    [InlineData("$.homeAddress", "'Address'")]
    [InlineData("$.homeAddress.street", "'Street'")]
    [InlineData("$.homeAddress.postalCode", "'Postal'")]
    [InlineData("$.contactedAt", "DateTime is not an allowed field kind")]
    [InlineData("$.attributes", "dictionaries")]
    [InlineData("$.phone", "'phone'")]
    public void Inspect_PhiLeakingEvent_ReportsProperty(string path, string reason)
    {
        var violations = PhiGuard.Inspect(FixtureCatalogs.Current.Find(LeakingEvent), PhiPolicy.Default);

        violations.ShouldContain(violation => violation.Path == path && violation.Reason.Contains(reason, StringComparison.Ordinal));
    }

    [Theory]
    [InlineData("$.caseId")]
    [InlineData("$.outcomeCode")]
    public void Inspect_PhiLeakingEvent_AcceptsAllowedProperties(string path)
    {
        var violations = PhiGuard.Inspect(FixtureCatalogs.Current.Find(LeakingEvent), PhiPolicy.Default);

        violations.ShouldNotContain(violation => violation.Path == path);
    }

    [Fact]
    public void Inspect_CleanEvent_HasNoViolations()
    {
        var violations = PhiGuard.Inspect(FixtureCatalogs.Current.Find(CleanEvent), PhiPolicy.Default);

        violations.ShouldBeEmpty();
    }

    [Fact]
    public void Inspect_ReviewedException_SuppressesOnlyThatProperty()
    {
        var policy = new PhiPolicy(new Dictionary<string, string>(StringComparer.Ordinal)
        {
            [$"{LeakingEvent}:$.outcome"] = "Self-test: a reviewed exception.",
        });

        var violations = PhiGuard.Inspect(FixtureCatalogs.Current.Find(LeakingEvent), policy);

        violations.Select(violation => violation.Path).ShouldSatisfyAllConditions(
            paths => paths.ShouldNotContain("$.outcome"),
            paths => paths.ShouldContain("$.notes"));
    }
}
