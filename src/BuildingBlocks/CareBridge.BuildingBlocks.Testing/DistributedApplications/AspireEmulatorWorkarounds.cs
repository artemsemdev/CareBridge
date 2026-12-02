using System.Runtime.InteropServices;
using Aspire.Hosting;
using Aspire.Hosting.ApplicationModel;
using CareBridge.BuildingBlocks.Testing.Containers;

namespace CareBridge.BuildingBlocks.Testing.DistributedApplications;

/// <summary>Workarounds for emulators that Aspire runs as containers.</summary>
public static class AspireEmulatorWorkarounds
{
    /// <summary>
    /// On arm64 hosts, replaces every <c>mssql/server</c> container image (the Service Bus emulator's SQL Server
    /// store) with Azure SQL Edge, which has a native arm64 image. SQL Server 2022 is amd64-only and crashes under
    /// Docker Desktop's QEMU emulation when Rosetta is off (messaging spike finding F-1). Does nothing on x64, or when
    /// <c>CAREBRIDGE_EMULATOR_SQL_IMAGE</c> is set to a SQL Server image.
    /// </summary>
    /// <param name="builder">The application builder.</param>
    public static void UseArm64SqlSidecar(IDistributedApplicationBuilder builder)
    {
        ArgumentNullException.ThrowIfNull(builder);

        if (RuntimeInformation.OSArchitecture != Architecture.Arm64
            || !ServiceBusEmulatorFixture.SqlImage.Contains("azure-sql-edge", StringComparison.Ordinal))
        {
            return;
        }

        builder.Eventing.Subscribe<BeforeStartEvent>((@event, _) =>
        {
            foreach (var resource in @event.Model.Resources.OfType<ContainerResource>())
            {
                if (resource.TryGetLastAnnotation<ContainerImageAnnotation>(out var image)
                    && image.Image.Contains("mssql/server", StringComparison.Ordinal))
                {
                    image.Registry = "mcr.microsoft.com";
                    image.Image = "azure-sql-edge";
                    image.Tag = "latest";
                }
            }

            return Task.CompletedTask;
        });
    }
}
