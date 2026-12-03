using Aspire.Hosting.ApplicationModel;
using Aspire.Hosting.Dotnet;

namespace CareBridge.AppHost;

/// <summary>Helpers that wire the v0.6 services exactly as their appsettings and Program.cs expect.</summary>
internal static class LegacyResourceExtensions
{
    private const string LegacyServicesDirectory = "../../services";

    /// <summary>
    /// Adds a v0.6 service from <c>src/services</c> on its fixed v0.6 port, with the RabbitMQ settings it reads
    /// (<c>RabbitMQ:Host</c>, <c>Port</c>, <c>User</c>, <c>Password</c>) and its <c>/ready</c> health check.
    /// </summary>
    public static IResourceBuilder<DotnetProjectResource> AddLegacyService(
        this IDistributedApplicationBuilder builder,
        string name,
        string projectDirectory,
        int port,
        IResourceBuilder<RabbitMQServerResource> rabbitMq)
    {
        var rabbitEndpoint = rabbitMq.Resource.PrimaryEndpoint;

        return builder.AddDotnetProject(name, $"{LegacyServicesDirectory}/{projectDirectory}")
            .WithHttpEndpoint(port: port, name: "http")
            // /ready covers the SQL Server and RabbitMQ checks of each service (Shared.Infrastructure).
            .WithHttpHealthCheck("/ready")
            // The v0.6 services rely on appsettings.Development.json (for example mock auth, connection-string defaults).
            .WithEnvironment("ASPNETCORE_ENVIRONMENT", "Development")
            .WithEnvironment("RabbitMQ__Host", rabbitEndpoint.Property(EndpointProperty.Host))
            .WithEnvironment("RabbitMQ__Port", rabbitEndpoint.Property(EndpointProperty.Port))
            .WithEnvironment("RabbitMQ__User", rabbitMq.Resource.UserNameReference)
            .WithEnvironment("RabbitMQ__Password", rabbitMq.Resource.PasswordParameter)
            .WaitFor(rabbitMq);
    }

    /// <summary>
    /// Injects <c>ConnectionStrings__{connectionName}</c> (the v0.6 key, such as <c>CaseDb</c>) and starts the
    /// service only after the legacy migrator has applied the EF Core migrations.
    /// </summary>
    public static IResourceBuilder<DotnetProjectResource> WithDatabase(
        this IResourceBuilder<DotnetProjectResource> service,
        IResourceBuilder<SqlServerDatabaseResource> database,
        string connectionName,
        IResourceBuilder<DotnetProjectResource> migrator)
    {
        return service
            .WithReference(database, connectionName)
            .WaitFor(database)
            .WaitForCompletion(migrator);
    }

    /// <summary>Sets the gateway's <c>Services:{key}</c> URL to the service's endpoint and waits for it.</summary>
    public static IResourceBuilder<DotnetProjectResource> WithDownstream(
        this IResourceBuilder<DotnetProjectResource> gateway,
        string key,
        IResourceBuilder<DotnetProjectResource> service)
    {
        return gateway
            .WithEnvironment($"Services__{key}", service.GetEndpoint("http"))
            .WaitFor(service);
    }

    /// <summary>
    /// Uses SQL Server 2022 on x64 and Azure SQL Edge on arm64. The SQL Server image is amd64-only and crashes
    /// under Docker Desktop's QEMU emulation when Rosetta is off (messaging spike finding F-1). Azure SQL Edge
    /// is retired (September 2025) but runs natively on arm64 and is good enough for a throwaway local store.
    /// </summary>
    public static IResourceBuilder<SqlServerServerResource> WithPlatformCompatibleImage(
        this IResourceBuilder<SqlServerServerResource> sqlServer,
        bool useAzureSqlEdge)
    {
        return useAzureSqlEdge
            ? sqlServer.WithImageRegistry("mcr.microsoft.com").WithImage("azure-sql-edge", "latest")
            : sqlServer.WithImageRegistry("mcr.microsoft.com").WithImage("mssql/server", "2022-latest");
    }
}
