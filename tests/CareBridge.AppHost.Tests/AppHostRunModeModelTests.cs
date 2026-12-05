using Aspire.Hosting.Azure;

namespace CareBridge.AppHost.Tests;

/// <summary>
/// The Azure landing zone (#57) is modeled for <c>aspire publish</c> only: in run mode the AppHost has the same local
/// resources as before and nothing that would provision Azure. Builds the model without starting it, so no Docker.
/// </summary>
public sealed class AppHostRunModeModelTests
{
    [Fact]
    public async Task RunMode_UsesLocalContainersAndEmulators_AndNoAzureResource()
    {
        var cancellationToken = TestContext.Current.CancellationToken;

        var appHost = await DistributedApplicationTestingBuilder.CreateAsync<Projects.CareBridge_AppHost>(
            ["--AppHost:PersistData=false"],
            cancellationToken);

        // PostgreSQL: the postgres:18 container that RunAsContainer puts in place of the Flexible Server.
        var postgres = Assert.IsType<PostgresServerResource>(Assert.Single(appHost.Resources, resource => resource.Name == "postgres"));
        Assert.True(postgres.TryGetLastAnnotation<ContainerImageAnnotation>(out var image));
        Assert.Equal("18", image.Tag);

        // Service Bus: the emulator. It is the only Azure resource in the model, so the Azure environment that Aspire
        // adds for it has nothing to provision.
        var azureResources = appHost.Resources.OfType<IAzureResource>().ToList();
        var serviceBus = Assert.IsType<AzureServiceBusResource>(Assert.Single(azureResources));
        Assert.Equal("messaging", serviceBus.Name);
        Assert.True(serviceBus.IsEmulator);

        // Nothing from the landing zone and no publish-only parameter.
        string[] publishOnly =
        [
            "aca", "logs", "appinsights", "keyvault", "budget", "budget-monthly-usd", "alert-email", "alert-routing",
            "slo-alerts", "workbook", "postgres-schedule", "postgres-auto-stop",
            "bff-dataprotection-key", "bff-oidc-authority", "bff-oidc-client-id", "entra-tenant-id", "care-management-api-client-id",
            "monitoring-api-client-id", "coordination-api-client-id", "notifications-api-client-id", "notifications-identity",
            "notifications-email", "audit-api-client-id", "postgres-admin-group-object-id", "postgres-admin-group-name",
            "insights-api-client-id",
        ];
        Assert.DoesNotContain(appHost.Resources, resource => publishOnly.Contains(resource.Name));
    }

    [Fact]
    public async Task RunMode_PinsTheServiceBusEmulatorImage_AndItsSqlServerImage()
    {
        var cancellationToken = TestContext.Current.CancellationToken;

        // SQL Server, as on the x64 CI runners (arm64 hosts get the retired, frozen Azure SQL Edge by default).
        var appHost = await DistributedApplicationTestingBuilder.CreateAsync<Projects.CareBridge_AppHost>(
            ["--AppHost:PersistData=false", "--AppHost:UseAzureSqlEdge=false"],
            cancellationToken);

        // #276: a moving tag could change how the emulator and its store start between two runs of the same commit.
        var serviceBus = Assert.Single(appHost.Resources.OfType<AzureServiceBusResource>());
        Assert.True(serviceBus.TryGetLastAnnotation<ContainerImageAnnotation>(out var emulator));
        Assert.Equal("azure-messaging/servicebus-emulator", emulator.Image);
        Assert.Matches(@"^\d+\.\d+\.\d+$", emulator.Tag);

        var sqlServer = Assert.Single(appHost.Resources.OfType<SqlServerServerResource>());
        Assert.True(sqlServer.TryGetLastAnnotation<ContainerImageAnnotation>(out var sql));
        Assert.Equal("mssql/server", sql.Image);
        Assert.Matches(@"^2022-CU\d+(-GDR\d+)?-ubuntu-\d+\.\d+$", sql.Tag);
    }
}
