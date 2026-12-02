using System.Globalization;
using Bogus;

namespace CareBridge.BuildingBlocks.Testing.Data;

/// <summary>
/// Seeded generators for synthetic test data (ADR-010, test strategy §8). Every value is generated from a seed,
/// so the same seed always gives the same data, and every human-readable value is obviously fake:
/// <list type="bullet">
/// <item>family names carry a <c>Test-</c> prefix (<c>Maria Test-Kuhn</c>);</item>
/// <item>MRNs use the <c>SYN-000123</c> format;</item>
/// <item>e-mail addresses use the reserved <c>example.com</c> domain;</item>
/// <item>phone numbers use the fictional <c>+1 555-01xx</c> range;</item>
/// <item>IDs are GUIDs drawn from the seeded generator.</item>
/// </list>
/// Clinical values may be realistic; identities never are.
/// </summary>
public static class SyntheticData
{
    /// <summary>The seed used when a builder or generator is not given one.</summary>
    public const int DefaultSeed = 20260115;

    /// <summary>The prefix that marks every generated family name as fake.</summary>
    public const string FamilyNamePrefix = "Test-";

    /// <summary>The prefix of every synthetic medical record number.</summary>
    public const string MrnPrefix = "SYN-";

    /// <summary>The reserved domain of every synthetic e-mail address (RFC 2606).</summary>
    public const string EmailDomain = "example.com";

    /// <summary>Creates a Bogus <see cref="Faker"/> whose random source is seeded, so its output is repeatable.</summary>
    /// <param name="seed">The seed.</param>
    /// <returns>A new faker. Do not share it between tests.</returns>
    public static Faker CreateFaker(int seed = DefaultSeed) => new("en") { Random = new Randomizer(seed) };

    /// <summary>Formats a synthetic medical record number.</summary>
    /// <param name="number">A number from 0 to 999999.</param>
    /// <returns>For example <c>SYN-000123</c>.</returns>
    public static string Mrn(int number)
    {
        ArgumentOutOfRangeException.ThrowIfNegative(number);
        ArgumentOutOfRangeException.ThrowIfGreaterThan(number, 999_999);
        return string.Create(CultureInfo.InvariantCulture, $"{MrnPrefix}{number:D6}");
    }

    /// <summary>Draws a synthetic medical record number.</summary>
    /// <param name="faker">A seeded faker.</param>
    /// <returns>For example <c>SYN-004711</c>.</returns>
    public static string NextMrn(this Faker faker)
    {
        ArgumentNullException.ThrowIfNull(faker);
        return Mrn(faker.Random.Int(1, 999_999));
    }

    /// <summary>Draws an obviously fake person name.</summary>
    /// <param name="faker">A seeded faker.</param>
    /// <returns>The given name and a family name with the <see cref="FamilyNamePrefix"/>.</returns>
    public static (string GivenName, string FamilyName) NextName(this Faker faker)
    {
        ArgumentNullException.ThrowIfNull(faker);
        return (faker.Name.FirstName(), FamilyNamePrefix + faker.Name.LastName());
    }

    /// <summary>Builds a synthetic e-mail address on <see cref="EmailDomain"/>.</summary>
    /// <param name="givenName">The given name.</param>
    /// <param name="familyName">The family name.</param>
    /// <returns>For example <c>maria.test-kuhn@example.com</c>.</returns>
    public static string Email(string givenName, string familyName)
    {
        ArgumentNullException.ThrowIfNull(givenName);
        ArgumentNullException.ThrowIfNull(familyName);
#pragma warning disable CA1308 // E-mail local parts are conventionally lower case; this is not a security comparison.
        var local = $"{givenName}.{familyName}".ToLowerInvariant().Replace(' ', '-');
#pragma warning restore CA1308
        return $"{local}@{EmailDomain}";
    }

    /// <summary>Draws a phone number from the fictional North American <c>555-0100</c> to <c>555-0199</c> range.</summary>
    /// <param name="faker">A seeded faker.</param>
    /// <returns>For example <c>+1-202-555-0142</c>.</returns>
    public static string NextPhone(this Faker faker)
    {
        ArgumentNullException.ThrowIfNull(faker);
        return string.Create(CultureInfo.InvariantCulture, $"+1-202-555-01{faker.Random.Int(0, 99):D2}");
    }
}
