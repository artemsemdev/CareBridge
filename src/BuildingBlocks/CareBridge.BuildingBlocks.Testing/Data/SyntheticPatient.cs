using Bogus;
using CareBridge.BuildingBlocks.Testing.Time;

namespace CareBridge.BuildingBlocks.Testing.Data;

/// <summary>
/// The identity part of a synthetic patient: what a context's own builders need to create a case, an enrollment or
/// a contact. Contexts map it to their own types; it is not a domain model.
/// </summary>
/// <param name="Id">The patient ID.</param>
/// <param name="Mrn">The synthetic medical record number (<c>SYN-000123</c>).</param>
/// <param name="GivenName">The given name.</param>
/// <param name="FamilyName">The family name, always with the <c>Test-</c> prefix.</param>
/// <param name="DateOfBirth">The date of birth.</param>
/// <param name="Email">An e-mail address on <c>example.com</c>.</param>
/// <param name="Phone">A phone number in the fictional <c>555-01xx</c> range.</param>
public sealed record SyntheticPatient(
    Guid Id,
    string Mrn,
    string GivenName,
    string FamilyName,
    DateOnly DateOfBirth,
    string Email,
    string Phone)
{
    /// <summary>Gets the display name, for example <c>Maria Test-Kuhn</c>.</summary>
    public string DisplayName => $"{GivenName} {FamilyName}";
}

/// <summary>Builds a <see cref="SyntheticPatient"/> with seeded defaults: an adult aged 45 to 90 on <see cref="TestClock.DefaultStart"/>.</summary>
public sealed class APatient : Builder<APatient, SyntheticPatient>
{
    private Guid? _id;
    private string? _mrn;
    private (string GivenName, string FamilyName)? _name;
    private DateOnly? _dateOfBirth;

    private APatient(int seed)
        : base(seed)
    {
    }

    /// <summary>Starts a builder with <see cref="SyntheticData.DefaultSeed"/>.</summary>
    /// <returns>A new builder.</returns>
    public static APatient Default() => new(SyntheticData.DefaultSeed);

    /// <summary>Starts a builder with a seed.</summary>
    /// <param name="seed">The seed.</param>
    /// <returns>A new builder.</returns>
    public static APatient WithSeedOf(int seed) => new(seed);

    /// <summary>Sets the patient ID.</summary>
    /// <param name="id">The ID.</param>
    /// <returns>This builder.</returns>
    public APatient WithId(Guid id) => With(() => _id = id);

    /// <summary>Sets the medical record number.</summary>
    /// <param name="mrn">An MRN in the <c>SYN-000123</c> format.</param>
    /// <returns>This builder.</returns>
    public APatient WithMrn(string mrn)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(mrn);
        if (!mrn.StartsWith(SyntheticData.MrnPrefix, StringComparison.Ordinal))
        {
            throw new ArgumentException($"Synthetic MRNs start with {SyntheticData.MrnPrefix} (ADR-010).", nameof(mrn));
        }

        return With(() => _mrn = mrn);
    }

    /// <summary>Sets the name. The family name gets the <c>Test-</c> prefix if it does not have it.</summary>
    /// <param name="givenName">The given name.</param>
    /// <param name="familyName">The family name.</param>
    /// <returns>This builder.</returns>
    public APatient WithName(string givenName, string familyName)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(givenName);
        ArgumentException.ThrowIfNullOrWhiteSpace(familyName);
        var marked = familyName.StartsWith(SyntheticData.FamilyNamePrefix, StringComparison.Ordinal)
            ? familyName
            : SyntheticData.FamilyNamePrefix + familyName;
        return With(() => _name = (givenName, marked));
    }

    /// <summary>Sets the date of birth.</summary>
    /// <param name="dateOfBirth">The date of birth.</param>
    /// <returns>This builder.</returns>
    public APatient BornOn(DateOnly dateOfBirth) => With(() => _dateOfBirth = dateOfBirth);

    /// <summary>Sets the date of birth so the patient is a given age on <see cref="TestClock.DefaultStart"/>.</summary>
    /// <param name="years">The age in whole years.</param>
    /// <returns>This builder.</returns>
    public APatient AgedYears(int years)
    {
        ArgumentOutOfRangeException.ThrowIfNegative(years);
        return BornOn(DateOnly.FromDateTime(TestClock.DefaultStart.UtcDateTime).AddYears(-years).AddDays(-1));
    }

    /// <inheritdoc />
    protected override SyntheticPatient Create(Faker faker)
    {
        ArgumentNullException.ThrowIfNull(faker);

        // Draw every default first, in a fixed order, so an override never shifts the other values.
        var id = faker.Random.Guid();
        var mrn = faker.NextMrn();
        var name = faker.NextName();
        var reference = DateOnly.FromDateTime(TestClock.DefaultStart.UtcDateTime);
        var dateOfBirth = reference.AddYears(-faker.Random.Int(45, 90)).AddDays(-faker.Random.Int(1, 364));
        var phone = faker.NextPhone();

        var (givenName, familyName) = _name ?? name;
        return new SyntheticPatient(
            _id ?? id,
            _mrn ?? mrn,
            givenName,
            familyName,
            _dateOfBirth ?? dateOfBirth,
            SyntheticData.Email(givenName, familyName),
            phone);
    }
}

/// <summary>
/// Object Mother: named synthetic patients for reusable scenarios (test strategy §5.3). Each call returns a new
/// builder, so a test can still adjust the scenario: <c>Patients.HeartFailureStoryPatient().WithMrn(...)</c>.
/// </summary>
public static class Patients
{
    /// <summary>
    /// The patient in the demo story: discharged after heart failure, the caseload Cora works on.
    /// Fixed identity so the story reads the same in tests, docs and the demo generator (#99).
    /// </summary>
    /// <returns>A builder for the story patient.</returns>
    public static APatient HeartFailureStoryPatient() =>
        APatient.Default()
            .WithId(new Guid("00000000-0000-4000-8000-000000000001"))
            .WithMrn(SyntheticData.Mrn(1))
            .WithName("Riley", "Test-Harper")
            .AgedYears(72);

    /// <summary>A patient with arbitrary seeded values, for tests that do not care who the patient is.</summary>
    /// <param name="seed">The seed.</param>
    /// <returns>A builder.</returns>
    public static APatient Any(int seed = SyntheticData.DefaultSeed) => APatient.WithSeedOf(seed);
}
