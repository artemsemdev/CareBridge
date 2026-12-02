using DotNet.Testcontainers.Configurations;

namespace CareBridge.BuildingBlocks.Testing.Categories;

/// <summary>
/// Decides whether Docker-dependent (integration) tests run. They run when a Docker endpoint answers, and are
/// reported as skipped otherwise, so a plain <c>dotnet test</c> works on a machine without Docker.
/// </summary>
/// <remarks>
/// CI sets <c>CAREBRIDGE_REQUIRE_DOCKER=true</c>. Then the tests always run, and a missing Docker endpoint fails
/// them instead of skipping them, so a broken runner can never turn the integration suite silently green.
/// </remarks>
public static class DockerAvailability
{
    /// <summary>The environment variable that makes Docker mandatory (<c>true</c> or <c>1</c>).</summary>
    public const string RequireDockerVariable = "CAREBRIDGE_REQUIRE_DOCKER";

    /// <summary>The skip reason shown for integration tests when Docker is not available.</summary>
    public const string SkipReason =
        "Docker is not available. Start Docker to run Category=Integration tests, or set "
        + RequireDockerVariable + "=true to fail instead of skipping.";

    private static readonly Lazy<bool> LazyIsAvailable = new(Detect);

    /// <summary>Gets a value indicating whether Testcontainers found a Docker endpoint that answers.</summary>
    public static bool IsAvailable => LazyIsAvailable.Value;

    /// <summary>Gets a value indicating whether <see cref="RequireDockerVariable"/> is set.</summary>
    public static bool IsRequired =>
        Environment.GetEnvironmentVariable(RequireDockerVariable) is { } value
        && (value.Equals("true", StringComparison.OrdinalIgnoreCase) || value == "1");

    /// <summary>
    /// Gets a value indicating whether integration tests and fixtures should run: Docker is available, or it is
    /// required (and a missing endpoint should fail the run).
    /// </summary>
    public static bool ShouldRun => IsAvailable || IsRequired;

    private static bool Detect()
    {
        try
        {
            // Testcontainers' auto-discovery only returns an endpoint that responded to a ping.
            return TestcontainersSettings.OS.DockerEndpointAuthConfig is not null;
        }
#pragma warning disable CA1031 // Any discovery failure means "no Docker"; the reason is in SkipReason.
        catch (Exception)
#pragma warning restore CA1031
        {
            return false;
        }
    }
}
