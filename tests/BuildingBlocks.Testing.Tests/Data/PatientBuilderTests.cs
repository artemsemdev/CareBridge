using CareBridge.BuildingBlocks.Testing.Data;
using CareBridge.BuildingBlocks.Testing.Time;
using CsCheck;

namespace BuildingBlocks.Testing.Tests.Data;

public sealed class PatientBuilderTests
{
    private const long Iterations = 200;

    [Fact]
    public void Build_SameSeed_BuildsEqualPatients()
    {
        Gen.Int.Sample(
            seed => APatient.WithSeedOf(seed).Build() == APatient.WithSeedOf(seed).Build(),
            iter: Iterations);
    }

    [Fact]
    public void Build_Twice_BuildsEqualPatients()
    {
        var builder = APatient.Default();

        var first = builder.Build();

        builder.Build().ShouldBe(first);
    }

    [Fact]
    public void Build_DifferentSeeds_BuildDifferentPatients()
    {
        var first = APatient.WithSeedOf(1).Build();

        var second = APatient.WithSeedOf(2).Build();

        second.ShouldNotBe(first);
    }

    [Fact]
    public void Build_AnySeed_IsObviouslySynthetic()
    {
        var earliestBirth = DateOnly.FromDateTime(TestClock.DefaultStart.UtcDateTime).AddYears(-91);
        var latestBirth = DateOnly.FromDateTime(TestClock.DefaultStart.UtcDateTime).AddYears(-45);

        Gen.Int.Sample(
            seed =>
            {
                var patient = APatient.WithSeedOf(seed).Build();
                return patient.FamilyName.StartsWith(SyntheticData.FamilyNamePrefix, StringComparison.Ordinal)
                    && System.Text.RegularExpressions.Regex.IsMatch(patient.Mrn, "^SYN-[0-9]{6}$")
                    && patient.Email.EndsWith("@example.com", StringComparison.Ordinal)
                    && System.Text.RegularExpressions.Regex.IsMatch(patient.Phone, @"^\+1-202-555-01[0-9]{2}$")
                    && patient.DateOfBirth > earliestBirth
                    && patient.DateOfBirth < latestBirth
                    && patient.Id != Guid.Empty;
            },
            iter: Iterations);
    }

    [Fact]
    public void WithMrn_Override_KeepsTheOtherDefaults()
    {
        var original = APatient.WithSeedOf(42).Build();

        var changed = APatient.WithSeedOf(42).WithMrn("SYN-000999").Build();

        changed.ShouldBe(original with { Mrn = "SYN-000999" });
    }

    [Fact]
    public void WithMrn_NotSynthetic_Throws()
    {
        var builder = APatient.Default();

        Should.Throw<ArgumentException>(() => builder.WithMrn("MRN-12345"));
    }

    [Fact]
    public void WithName_FamilyNameWithoutPrefix_AddsTestPrefix()
    {
        var patient = APatient.Default().WithName("Sam", "Lane").Build();

        patient.ShouldSatisfyAllConditions(
            () => patient.DisplayName.ShouldBe("Sam Test-Lane"),
            () => patient.Email.ShouldBe("sam.test-lane@example.com"));
    }

    [Fact]
    public void BuildMany_SameSeed_BuildsTheSameDistinctList()
    {
        var first = APatient.WithSeedOf(7).BuildMany(5);

        var second = APatient.WithSeedOf(7).BuildMany(5);

        second.ShouldSatisfyAllConditions(
            () => second.ShouldBe(first),
            () => second.Select(p => p.Id).Distinct().Count().ShouldBe(5));
    }

    [Fact]
    public void HeartFailureStoryPatient_Always_HasTheStoryIdentity()
    {
        var patient = Patients.HeartFailureStoryPatient().Build();

        patient.ShouldSatisfyAllConditions(
            () => patient.Id.ShouldBe(new Guid("00000000-0000-4000-8000-000000000001")),
            () => patient.Mrn.ShouldBe("SYN-000001"),
            () => patient.DisplayName.ShouldBe("Riley Test-Harper"),
            () => patient.Email.ShouldBe("riley.test-harper@example.com"),
            () => patient.DateOfBirth.ShouldBe(new DateOnly(1954, 1, 14)));
    }

    [Fact]
    public void Build_DefaultSeed_IsPinned()
    {
        // Pins the generated values: a Bogus upgrade or a builder change that alters seeded data fails here.
        var patient = APatient.Default().Build();

        patient.ShouldBe(PinnedDefaultPatient);
    }

    private static readonly SyntheticPatient PinnedDefaultPatient = new(
        new Guid("f29cfc98-1e47-c182-e57a-65b91c6297bd"),
        "SYN-964758",
        "Maia",
        "Test-Schumm",
        new DateOnly(1946, 11, 2),
        "maia.test-schumm@example.com",
        "+1-202-555-0155");
}
