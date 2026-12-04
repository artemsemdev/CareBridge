using Aspire.Hosting.ApplicationModel;

namespace CareBridge.AppHost;

/// <summary>The image of the SQL Server container that stores the Service Bus emulator's state.</summary>
internal static class SqlServerImageExtensions
{
    /// <summary>
    /// Uses SQL Server 2022 on x64 and Azure SQL Edge on arm64, for the SQL Server behind the Service Bus emulator. The
    /// SQL Server image is amd64-only and crashes under Docker Desktop's QEMU emulation when Rosetta is off (messaging
    /// spike finding F-1). Azure SQL Edge is retired (September 2025) but runs natively on arm64 and is good enough for a
    /// throwaway local store.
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
