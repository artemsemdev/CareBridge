using Aspire.Hosting;
using Aspire.Hosting.ApplicationModel;
using Aspire.Hosting.Dotnet;

namespace CareBridge.Hosting;

/// <summary>
/// AppHost helpers for the v2 bounded contexts: one shared PostgreSQL 18 server with a database per context
/// (ADR-015), and per context a migration worker that must finish before the context's API starts (#38).
/// </summary>
public static class CareBridgeHostingExtensions
{
    /// <summary>The resource name of the shared PostgreSQL server.</summary>
    public const string PostgresServerName = "postgres";

    /// <summary>The PostgreSQL image tag (ADR-015: PostgreSQL 18).</summary>
    public const string PostgresImageTag = "18";

    /// <summary>The HTTP endpoint name of a context API.</summary>
    public const string HttpEndpointName = "http";

    /// <summary>The readiness probe path that <c>MapDefaultEndpoints</c> in ServiceDefaults maps.</summary>
    public const string ReadinessPath = "/health/ready";

    /// <summary>
    /// Adds the shared PostgreSQL 18 server, resource <see cref="PostgresServerName"/>. The superuser password is a
    /// generated Aspire parameter, never a value in a tracked file.
    /// </summary>
    /// <param name="builder">The AppHost builder.</param>
    /// <param name="persistData">Keep the data in a Docker volume between runs.</param>
    /// <returns>The server resource builder.</returns>
    public static IResourceBuilder<PostgresServerResource> AddCareBridgePostgres(this IDistributedApplicationBuilder builder, bool persistData)
    {
        ArgumentNullException.ThrowIfNull(builder);

        var postgres = builder.AddPostgres(PostgresServerName)
            .WithImageTag(PostgresImageTag);

        return persistData ? postgres.WithDataVolume() : postgres;
    }

    /// <summary>
    /// Adds a bounded context: its database on the shared PostgreSQL server, its migrator and its API.
    /// <list type="bullet">
    /// <item><description>
    /// Database resource <c>{name}-db</c>, PostgreSQL database <c>{name}</c> with hyphens replaced by underscores.
    /// Aspire creates it when the server is ready. The resource name is also the connection name that the context
    /// passes to <c>AddCareBridgeDbContext</c>.
    /// </description></item>
    /// <item><description>
    /// Migrator resource <c>{name}-migrator</c>: references the database, waits for it, applies the migrations, runs
    /// the seeders and exits.
    /// </description></item>
    /// <item><description>
    /// API resource <c>{name}</c> (its service discovery name): references the database and starts only after the
    /// migrator has exited with code 0 (<c>WaitForCompletion</c>). It gets an HTTP endpoint named
    /// <see cref="HttpEndpointName"/> and a health check on <see cref="ReadinessPath"/>.
    /// </description></item>
    /// </list>
    /// </summary>
    /// <param name="builder">The AppHost builder.</param>
    /// <param name="name">The context name in kebab case, for example <c>care-management</c>.</param>
    /// <param name="apiProjectPath">Path of the context's API project, relative to the AppHost directory.</param>
    /// <param name="migratorProjectPath">Path of the context's migrator project, relative to the AppHost directory.</param>
    /// <param name="postgres">
    /// The PostgreSQL server. Defaults to the one named <see cref="PostgresServerName"/>, added with
    /// <see cref="AddCareBridgePostgres"/>.
    /// </param>
    /// <returns>The three resources, for further configuration such as messaging references.</returns>
    public static CareBridgeContextResources AddCareBridgeContext(
        this IDistributedApplicationBuilder builder,
        string name,
        string apiProjectPath,
        string migratorProjectPath,
        IResourceBuilder<PostgresServerResource>? postgres = null)
    {
        ArgumentNullException.ThrowIfNull(builder);
        ArgumentException.ThrowIfNullOrWhiteSpace(name);
        ArgumentException.ThrowIfNullOrWhiteSpace(apiProjectPath);
        ArgumentException.ThrowIfNullOrWhiteSpace(migratorProjectPath);

        postgres ??= builder.TryCreateResourceBuilder<PostgresServerResource>(PostgresServerName, out var shared)
            ? shared
            : throw new InvalidOperationException(
                $"Add the shared PostgreSQL server with AddCareBridgePostgres() before adding the context '{name}'.");

        var database = postgres.AddDatabase($"{name}-db", name.Replace('-', '_'));

        // Launch profiles are not committed (.gitignore), so every setting comes from the AppHost.
        var migrator = builder.AddDotnetProject($"{name}-migrator", migratorProjectPath, ExcludeLaunchProfile)
            .WithReference(database)
            .WaitFor(database);

        var api = builder.AddDotnetProject(name, apiProjectPath, ExcludeLaunchProfile)
            .WithHttpEndpoint(name: HttpEndpointName)
            .WithHttpHealthCheck(ReadinessPath)
            .WithReference(database)
            .WaitFor(database)
            .WaitForCompletion(migrator);

        return new CareBridgeContextResources(database, migrator, api);
    }

    private static void ExcludeLaunchProfile(ProjectResourceOptions options) => options.ExcludeLaunchProfile = true;
}
