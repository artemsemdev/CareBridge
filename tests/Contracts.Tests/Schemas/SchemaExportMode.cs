namespace Contracts.Tests.Schemas;

/// <summary>
/// The local switch that lets the contract tests write <c>contracts/events/*.schema.json</c> and accept the schema
/// snapshots, instead of only comparing:
/// <code>CAREBRIDGE_EXPORT_EVENT_SCHEMAS=true dotnet test tests/Contracts.Tests</code>
/// A breaking change is never written or accepted. On a build server (<c>CI=true</c>) the switch is ignored and
/// <see cref="EventContractTests.ExportMode_IsNotUsedOnBuildServers"/> fails, so CI only ever compares.
/// </summary>
internal static class SchemaExportMode
{
    public const string VariableName = "CAREBRIDGE_EXPORT_EVENT_SCHEMAS";

    public static bool IsRequested => IsTrue(Environment.GetEnvironmentVariable(VariableName));

    public static bool IsBuildServer => IsTrue(Environment.GetEnvironmentVariable("CI"));

    public static bool IsEnabled => IsRequested && !IsBuildServer;

    private static bool IsTrue(string? value) =>
        string.Equals(value, "true", StringComparison.OrdinalIgnoreCase) || value == "1";
}
