using Aspire.Hosting.ApplicationModel;

namespace CareBridge.AppHost;

/// <summary>The image of the SQL Server container that stores the Service Bus emulator's state.</summary>
internal static class SqlServerImageExtensions
{
    /// <summary>
    /// SQL Server 2022 on x64, pinned (#276): the build <c>2022-latest</c> pointed to when it was pinned, so a new
    /// cumulative update cannot change how the emulator's store starts without a change here. Move it on deliberately,
    /// with an AppHost smoke test and an E2E run.
    /// </summary>
    public const string SqlServerTag = "2022-CU27-GDR2-ubuntu-22.04";

    /// <summary>
    /// Azure SQL Edge on arm64. Retired (September 2025): <c>latest</c> has been the same 2023 build (1.0.7) since, so it
    /// cannot move.
    /// </summary>
    public const string AzureSqlEdgeTag = "latest";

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
            ? sqlServer.WithImageRegistry("mcr.microsoft.com").WithImage("azure-sql-edge", AzureSqlEdgeTag)
            : sqlServer.WithImageRegistry("mcr.microsoft.com").WithImage("mssql/server", SqlServerTag);
    }
}
