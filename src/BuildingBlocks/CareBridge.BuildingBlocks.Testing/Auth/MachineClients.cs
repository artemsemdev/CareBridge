using CareBridge.BuildingBlocks.Security;

namespace CareBridge.BuildingBlocks.Testing.Auth;

/// <summary>
/// A machine client (ADR-018 §3, #73): an application that calls a context API with a client credentials token of its own,
/// with <c>azp</c> its client ID, the service account's <c>sub</c>, no <c>name</c> and application roles only.
/// </summary>
/// <param name="Key">The short key used in test names, for example <c>device-simulator</c>.</param>
/// <param name="ClientId">The client ID, the token's <c>azp</c>.</param>
/// <param name="Subject">The stable synthetic subject of its service account (<c>sub</c> claim).</param>
/// <param name="Role">The application role it holds (<c>roles</c> claim), from <see cref="ApplicationRoles"/>.</param>
/// <param name="Audience">The context audience it is allowed to call; the first of <see cref="Audiences"/>.</param>
/// <param name="OtherAudiences">The other audiences it may call, each with a token of its own (#99).</param>
public sealed record MachineClient(string Key, string ClientId, string Subject, string Role, string Audience, IReadOnlyList<string>? OtherAudiences = null)
{
    /// <summary>Gets every audience it may call.</summary>
    public IReadOnlyList<string> Audiences => [Audience, .. OtherAudiences ?? []];

    /// <summary>Returns whether the client's application role grants <paramref name="permission"/>.</summary>
    /// <param name="permission">A permission from <see cref="Permissions"/>.</param>
    /// <returns><see langword="true"/> if <see cref="ApplicationRolePermissions"/> grants it.</returns>
    public bool IsGranted(string permission) => ApplicationRolePermissions.Grants(Role, permission);

    /// <inheritdoc />
    public override string ToString() => Key;
}

/// <summary>Object Mother for the machine clients of the realm. Subjects are synthetic and stable.</summary>
public static class MachineClients
{
    /// <summary>The remote-monitoring device simulator (tools/DeviceSimulator): records readings through monitoring.</summary>
    public static readonly MachineClient DeviceSimulator = new(
        "device-simulator",
        "carebridge-device-simulator",
        "synthetic-device-simulator",
        ApplicationRoles.ObservationsIngest,
        "carebridge-monitoring");

    /// <summary>
    /// The synthetic data generator and demo reset (tools/SyntheticData, #99): populates the demo through care management,
    /// monitoring and coordination, with one token per audience.
    /// </summary>
    public static readonly MachineClient SyntheticData = new(
        "synthetic-data",
        "carebridge-synthetic-data",
        "synthetic-data-generator",
        ApplicationRoles.SyntheticDataGenerate,
        "carebridge-care-management",
        ["carebridge-monitoring", "carebridge-coordination"]);

    /// <summary>Gets every machine client.</summary>
    public static IReadOnlyList<MachineClient> All { get; } = [DeviceSimulator, SyntheticData];

    /// <summary>Finds a machine client by its key.</summary>
    /// <param name="key">The key, for example <c>device-simulator</c>.</param>
    /// <returns>The machine client.</returns>
    /// <exception cref="ArgumentException">No machine client has the key.</exception>
    public static MachineClient ByKey(string key) =>
        All.FirstOrDefault(client => string.Equals(client.Key, key, StringComparison.OrdinalIgnoreCase))
        ?? throw new ArgumentException($"Unknown machine client '{key}'. Known: {string.Join(", ", All)}.", nameof(key));
}
