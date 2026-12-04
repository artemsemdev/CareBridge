using Microsoft.Extensions.Logging.Abstractions;

namespace CareBridge.AppHost.Tests;

/// <summary>
/// How the AppHost wires the v2 BFF (#49, ADR-018 §1) in run mode, read from the application model without starting
/// anything: its fixed HTTPS URL, its database and migrator, Keycloak, the SPA dev server and the legacy stack.
/// </summary>
public sealed class AppHostBffModelTests
{
    [Fact]
    public async Task Bff_ListensOnTheBffUrl_OverHttps_InDevelopment()
    {
        var bff = await GetBffAsync([]);

        var https = Assert.Single(bff.Annotations.OfType<EndpointAnnotation>(), endpoint => endpoint.Name == "https");
        Assert.Equal("https", https.UriScheme);
        Assert.Equal(7100, https.Port);
        // Kestrel listens on the port itself, so the URL the realm's redirect URIs use is never a randomized proxy port.
        Assert.False(https.IsProxied);
        Assert.Contains(bff.Annotations.OfType<EndpointAnnotation>(), endpoint => endpoint.Name == "http");

        var environment = await GetEnvironmentAsync(bff);
        Assert.Equal("Development", environment["ASPNETCORE_ENVIRONMENT"]);
    }

    [Fact]
    public async Task Bff_FollowsAppHostBffUrl()
    {
        var bff = await GetBffAsync(["--AppHost:BffUrl=https://localhost:7200"]);

        Assert.Equal(7200, Assert.Single(bff.Annotations.OfType<EndpointAnnotation>(), endpoint => endpoint.Name == "https").Port);
    }

    [Fact]
    public async Task Bff_SignsInWithTheKeycloakRealm_AsTheConfidentialClient()
    {
        var environment = await GetEnvironmentAsync(await GetBffAsync([]));

        Assert.Contains("keycloak", environment["Bff__Authority"], StringComparison.Ordinal);
        Assert.EndsWith("/realms/carebridge", environment["Bff__Authority"], StringComparison.Ordinal);
        Assert.Equal("carebridge-bff", environment["Bff__ClientId"]);
        Assert.Equal("{keycloak-bff-secret.value}", environment["Bff__ClientSecret"]);
        Assert.Equal("false", environment["Bff__RequireHttpsMetadata"]);
    }

    [Fact]
    public async Task Bff_HasItsOwnDatabase_AndStartsAfterItsMigratorHasFinished()
    {
        var cancellationToken = TestContext.Current.CancellationToken;
        var appHost = await DistributedApplicationTestingBuilder.CreateAsync<Projects.CareBridge_AppHost>(cancellationToken);

        var database = Assert.IsType<PostgresDatabaseResource>(Assert.Single(appHost.Resources, resource => resource.Name == "bff-db"));
        Assert.Equal("bff", database.DatabaseName);
        var migrator = Assert.Single(appHost.Resources, resource => resource.Name == "bff-migrator");
        var bff = Assert.Single(appHost.Resources, resource => resource.Name == "bff");

        Assert.Contains(bff.Annotations.OfType<WaitAnnotation>(), wait => wait.Resource == migrator && wait.WaitType == WaitType.WaitForCompletion);
        Assert.Contains(bff.Annotations.OfType<WaitAnnotation>(), wait => wait.Resource.Name == "keycloak");
        Assert.Contains("ConnectionStrings__bff-db", (await GetEnvironmentAsync(bff)).Keys);
        Assert.Contains("ConnectionStrings__bff-db", (await GetEnvironmentAsync(migrator)).Keys);
    }

    [Theory]
    [InlineData("care-management")]
    [InlineData("monitoring")]
    [InlineData("coordination")]
    public async Task Bff_WaitsForTheContextApisItRoutesTo(string context)
    {
        var cancellationToken = TestContext.Current.CancellationToken;
        var appHost = await DistributedApplicationTestingBuilder.CreateAsync<Projects.CareBridge_AppHost>(cancellationToken);

        var bff = Assert.Single(appHost.Resources, resource => resource.Name == "bff");

        // A healthy BFF means its context routes answer: the E2E tests and the SPA reach a context only through it.
        Assert.Contains(bff.Annotations.OfType<WaitAnnotation>(), wait => wait.Resource.Name == context && wait.WaitType == WaitType.WaitUntilHealthy);
    }

    [Fact]
    public async Task Bff_ServesTheSpaDevServer_AndRoutesTheLegacyStack()
    {
        var environment = await GetEnvironmentAsync(await GetBffAsync([]));

        Assert.Contains("web", environment["Bff__Spa__DevServerAddress"], StringComparison.Ordinal);
        Assert.Contains("legacy-gateway", environment["Bff__Legacy__GatewayAddress"], StringComparison.Ordinal);
        Assert.Contains("legacy-ui", environment["Bff__Legacy__UiAddress"], StringComparison.Ordinal);
    }

    [Fact]
    public async Task Bff_WithoutTheSpas_HasNoDevServerRoutes()
    {
        var environment = await GetEnvironmentAsync(await GetBffAsync(["--AppHost:IncludeWeb=false", "--AppHost:IncludeLegacyUi=false"]));

        Assert.DoesNotContain("Bff__Spa__DevServerAddress", environment.Keys);
        Assert.DoesNotContain("Bff__Legacy__UiAddress", environment.Keys);
    }

    [Fact]
    public async Task WithoutTheLegacyStack_NoLegacyResourceIsAdded_AndTheBffHasNoLegacyRoutes()
    {
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var appHost = await DistributedApplicationTestingBuilder.CreateAsync<Projects.CareBridge_AppHost>(
            ["--AppHost:IncludeLegacy=false"],
            cancellationToken);

        // The switch the end-to-end smoke tests use (tests/e2e, #56): RabbitMQ, the services, the gateway and the legacy
        // SPA are all left out, IncludeLegacyUi notwithstanding.
        Assert.DoesNotContain(appHost.Resources, resource => resource.Name.StartsWith("legacy-", StringComparison.Ordinal));

        var environment = await GetEnvironmentAsync(Assert.Single(appHost.Resources, resource => resource.Name == "bff"));
        Assert.DoesNotContain("Bff__Legacy__GatewayAddress", environment.Keys);
        Assert.DoesNotContain("Bff__Legacy__UiAddress", environment.Keys);

        // The v2 stack is unchanged.
        Assert.Contains("web", environment["Bff__Spa__DevServerAddress"], StringComparison.Ordinal);
        Assert.Contains("keycloak", environment["Bff__Authority"], StringComparison.Ordinal);
        string[] v2 =
        [
            "postgres", "bff-db", "bff-migrator", "messaging", "keycloak", "mailpit", "web",
            "care-management-db", "care-management-migrator", "care-management",
            "monitoring-db", "monitoring-migrator", "monitoring",
            "coordination-db", "coordination-migrator", "coordination",
            "notifications-db", "notifications-migrator", "notifications",
            "audit-db", "audit-migrator", "audit",
            "insights-db", "insights-migrator", "insights",
        ];
        Assert.All(v2, name => Assert.Contains(appHost.Resources, resource => resource.Name == name));
    }

    [Fact]
    public async Task LegacyGateway_HasNoMockUser_AndTheLegacyUiIsServedUnderLegacy()
    {
        var cancellationToken = TestContext.Current.CancellationToken;
        var appHost = await DistributedApplicationTestingBuilder.CreateAsync<Projects.CareBridge_AppHost>(cancellationToken);

        var gateway = Assert.Single(appHost.Resources, resource => resource.Name == "legacy-gateway");
        Assert.Equal("false", (await GetEnvironmentAsync(gateway))["Auth__UseMockAuth"]);

        var legacyUi = Assert.Single(appHost.Resources, resource => resource.Name == "legacy-ui");
        var legacyEnvironment = await GetEnvironmentAsync(legacyUi);
        Assert.Equal("/legacy/", legacyEnvironment["CAREBRIDGE_LEGACY_UI_BASE"]);
        Assert.Equal(string.Empty, legacyEnvironment["VITE_API_URL"]);
    }

    [Fact]
    public async Task TheLegacyStack_IsDownToAuditReportingAndTheGateway_AfterTheCoordinationCutover()
    {
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var appHost = await DistributedApplicationTestingBuilder.CreateAsync<Projects.CareBridge_AppHost>(
            ["--AppHost:IncludeLegacyUi=false"],
            cancellationToken);

        // The coordination cutover (#83) deleted the task, appointment and notification services, the last legacy
        // services with a database, so their databases, SQL Server and the EF Core migrator went with them. The
        // remaining services (audit and reporting) keep their state in memory and need only RabbitMQ. Aspire's hidden
        // "<project>-rebuilder" helpers are left out.
        string[] legacy = ["legacy-audit", "legacy-gateway", "legacy-rabbitmq", "legacy-reporting"];
        Assert.Equal(
            legacy,
            appHost.Resources
                .Where(resource => resource is not ParameterResource
                    && resource.Name.StartsWith("legacy-", StringComparison.Ordinal)
                    && !resource.Name.EndsWith("-rebuilder", StringComparison.Ordinal))
                .Select(resource => resource.Name)
                .Order(StringComparer.Ordinal));
        Assert.DoesNotContain(appHost.Resources, resource => resource.Name == "legacy-sql-password");

        var gateway = await GetEnvironmentAsync(Assert.Single(appHost.Resources, resource => resource.Name == "legacy-gateway"));
        Assert.Contains("Services__ReportingService", gateway.Keys);
        Assert.Contains("Services__AuditService", gateway.Keys);
        Assert.DoesNotContain("Services__TaskService", gateway.Keys);
        Assert.DoesNotContain("Services__AppointmentService", gateway.Keys);
    }

    private static async Task<IResource> GetBffAsync(string[] args)
    {
        var appHost = await DistributedApplicationTestingBuilder.CreateAsync<Projects.CareBridge_AppHost>(args, TestContext.Current.CancellationToken);
        return Assert.Single(appHost.Resources, resource => resource.Name == "bff");
    }

    // The publish operation renders references as expressions ({keycloak.bindings.http.url}, {keycloak-bff-secret.value})
    // instead of resolving them, so nothing has to be allocated or started.
    private static async Task<Dictionary<string, string>> GetEnvironmentAsync(IResource resource)
    {
        var configuration = await ExecutionConfigurationBuilder.Create(resource)
            .WithEnvironmentVariablesConfig()
            .BuildAsync(
                new DistributedApplicationExecutionContext(DistributedApplicationOperation.Publish),
                NullLogger.Instance,
                TestContext.Current.CancellationToken);

        Assert.Null(configuration.Exception);
        return configuration.EnvironmentVariables.ToDictionary(variable => variable.Key, variable => variable.Value, StringComparer.Ordinal);
    }
}
