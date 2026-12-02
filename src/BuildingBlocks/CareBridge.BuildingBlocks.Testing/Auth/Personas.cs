using System.Security.Claims;
using CareBridge.BuildingBlocks.Security;

namespace CareBridge.BuildingBlocks.Testing.Auth;

/// <summary>A demo persona from ADR-018 §4.</summary>
/// <param name="Key">The short key used in test names and headers, for example <c>cora</c>.</param>
/// <param name="DisplayName">The display name (<c>name</c> claim).</param>
/// <param name="Subject">The stable synthetic subject (<c>sub</c> claim).</param>
/// <param name="Role">The application role (<c>roles</c> claim).</param>
/// <param name="Email">A synthetic e-mail address on <c>example.com</c>.</param>
public sealed record Persona(string Key, string DisplayName, string Subject, string Role, string Email)
{
    /// <summary>Creates the persona's principal; see <see cref="PersonaPrincipal.Create"/>.</summary>
    /// <param name="authenticationType">The authentication type, which makes the identity authenticated.</param>
    /// <returns>A new principal.</returns>
    public ClaimsPrincipal ToPrincipal(string authenticationType = PersonaPrincipal.DefaultAuthenticationType) =>
        PersonaPrincipal.Create(this, authenticationType);

    /// <summary>Returns whether the persona's role grants <paramref name="permission"/> in the ADR-018 matrix.</summary>
    /// <param name="permission">A permission from <see cref="Security.Permissions"/>.</param>
    /// <returns><see langword="true"/> if <see cref="RolePermissions"/> has a tick for the persona's role.</returns>
    public bool IsGranted(string permission) => RolePermissions.Grants(Role, permission);

    /// <inheritdoc />
    public override string ToString() => Key;
}

/// <summary>Object Mother for the four demo personas (ADR-018 §4). Subjects are synthetic and stable.</summary>
public static class Personas
{
    /// <summary>Cora, care coordinator.</summary>
    public static readonly Persona Cora = new(
        "cora", "Cora", "synthetic-persona-cora", Roles.CareCoordinator, "cora@example.com");

    /// <summary>Dr. Lee, clinician.</summary>
    public static readonly Persona DrLee = new(
        "dr-lee", "Dr. Lee", "synthetic-persona-dr-lee", Roles.Clinician, "dr.lee@example.com");

    /// <summary>Omar, operations manager.</summary>
    public static readonly Persona Omar = new(
        "omar", "Omar", "synthetic-persona-omar", Roles.OpsManager, "omar@example.com");

    /// <summary>Ava, auditor.</summary>
    public static readonly Persona Ava = new(
        "ava", "Ava", "synthetic-persona-ava", Roles.Auditor, "ava@example.com");

    /// <summary>Gets all four personas, in the order of the ADR-018 matrix.</summary>
    public static IReadOnlyList<Persona> All { get; } = [Cora, DrLee, Omar, Ava];

    /// <summary>
    /// Gets the persona keys as theory data, for authorization-matrix theories. Keys (not <see cref="Persona"/>
    /// objects) keep the rows serializable, so each persona is discovered and reported as its own test; resolve the
    /// persona with <see cref="ByKey"/>.
    /// </summary>
    public static TheoryData<string> AllKeysAsTheoryData => [.. All.Select(persona => persona.Key)];

    /// <summary>Finds a persona by its key.</summary>
    /// <param name="key">The key, for example <c>dr-lee</c>.</param>
    /// <returns>The persona.</returns>
    /// <exception cref="ArgumentException">No persona has the key.</exception>
    public static Persona ByKey(string key) =>
        TryGetByKey(key, out var persona)
            ? persona
            : throw new ArgumentException($"Unknown persona '{key}'. Known: {string.Join(", ", All)}.", nameof(key));

    /// <summary>Finds a persona by its key.</summary>
    /// <param name="key">The key, for example <c>dr-lee</c>.</param>
    /// <param name="persona">The persona, if found.</param>
    /// <returns><see langword="true"/> if a persona has the key.</returns>
    public static bool TryGetByKey(string? key, [System.Diagnostics.CodeAnalysis.NotNullWhen(true)] out Persona? persona)
    {
        persona = All.FirstOrDefault(p => string.Equals(p.Key, key, StringComparison.OrdinalIgnoreCase));
        return persona is not null;
    }
}

/// <summary>Creates <see cref="ClaimsPrincipal"/> instances for personas.</summary>
public static class PersonaPrincipal
{
    /// <summary>The authentication type used when none is given.</summary>
    public const string DefaultAuthenticationType = "CareBridgeTest";

    /// <summary>
    /// Creates a principal with the claims the services read: <c>sub</c>, <c>name</c> and <c>roles</c>. The identity's
    /// name and role claim types are <c>name</c> and <c>roles</c>, so <see cref="ClaimsPrincipal.IsInRole"/> and
    /// <c>Identity.Name</c> work as they do with the real <c>JwtBearer</c> setup (<c>MapInboundClaims = false</c>).
    /// </summary>
    /// <param name="persona">The persona.</param>
    /// <param name="authenticationType">The authentication type, which makes the identity authenticated.</param>
    /// <returns>A new principal.</returns>
    public static ClaimsPrincipal Create(Persona persona, string authenticationType = DefaultAuthenticationType)
    {
        ArgumentNullException.ThrowIfNull(persona);

        var identity = new ClaimsIdentity(
            [
                new Claim(CareBridgeClaimTypes.Subject, persona.Subject),
                new Claim(CareBridgeClaimTypes.Name, persona.DisplayName),
                new Claim(CareBridgeClaimTypes.Roles, persona.Role),
            ],
            authenticationType,
            CareBridgeClaimTypes.Name,
            CareBridgeClaimTypes.Roles);

        return new ClaimsPrincipal(identity);
    }
}
