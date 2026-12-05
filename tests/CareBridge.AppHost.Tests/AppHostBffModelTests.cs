using Microsoft.Extensions.Logging.Abstractions;

namespace CareBridge.AppHost.Tests;

/// <summary>
/// How the AppHost wires the v2 BFF (#49, ADR-018 §1) in run mode, read from the application model without starting
/// anything: its fixed HTTPS URL, its database and migrator, Keycloak and the SPA dev server.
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

    [Theory]
    [InlineData("cora", "cora", "keycloak-cora-password")]
    [InlineData("dr-lee", "dr.lee", "keycloak-dr-lee-password")]
    [InlineData("omar", "omar", "keycloak-omar-password")]
    [InlineData("ava", "ava", "keycloak-ava-password")]
    public async Task Bff_HasTheDemoSignIn_WithEachPersonasPasswordParameter_ByDefault(string key, string userName, string passwordParameter)
    {
        var environment = await GetEnvironmentAsync(await GetBffAsync([]));

        // #100: the landing page's one-click sign-in. The password is the persona's generated secret parameter, never a value.
        Assert.Equal("true", environment["Bff__DemoSignIn__Enabled"]);
        Assert.Equal(userName, environment[$"Bff__DemoSignIn__Personas__{key}__UserName"]);
        Assert.Equal($"{{{passwordParameter}.value}}", environment[$"Bff__DemoSignIn__Personas__{key}__Password"]);
    }

    [Fact]
    public async Task Bff_WithoutTheDemoSignIn_HasNoDemoSettings()
    {
        var environment = await GetEnvironmentAsync(await GetBffAsync(["--AppHost:DemoSignIn=false"]));

        Assert.DoesNotContain(environment.Keys, key => key.StartsWith("Bff__DemoSignIn__", StringComparison.Ordinal));
    }

    [Fact]
    public async Task Bff_ServesTheSpaDevServer()
    {
        var environment = await GetEnvironmentAsync(await GetBffAsync([]));

        Assert.Contains("web", environment["Bff__Spa__DevServerAddress"], StringComparison.Ordinal);
    }

    [Fact]
    public async Task Bff_WithoutTheSpa_HasNoDevServerRoute()
    {
        var environment = await GetEnvironmentAsync(await GetBffAsync(["--AppHost:IncludeWeb=false"]));

        Assert.DoesNotContain("Bff__Spa__DevServerAddress", environment.Keys);
    }

    [Fact]
    public async Task TheAppHost_RunsTheV2StackOnly()
    {
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var appHost = await DistributedApplicationTestingBuilder.CreateAsync<Projects.CareBridge_AppHost>(cancellationToken);

        // The legacy cutover (#89) deleted the v0.6 stack: no legacy resource, no RabbitMQ, and no SQL Server but the one
        // that stores the Service Bus emulator's state. The BFF has no legacy settings.
        Assert.DoesNotContain(appHost.Resources, resource => resource.Name.StartsWith("legacy-", StringComparison.Ordinal));
        Assert.DoesNotContain(
            appHost.Resources,
            resource => resource.Annotations.OfType<ContainerImageAnnotation>().Any(image => image.Image.Contains("rabbitmq", StringComparison.OrdinalIgnoreCase)));
        var sqlServer = Assert.Single(appHost.Resources.OfType<SqlServerServerResource>());
        Assert.StartsWith("messaging", sqlServer.Name, StringComparison.Ordinal);

        var environment = await GetEnvironmentAsync(Assert.Single(appHost.Resources, resource => resource.Name == "bff"));
        Assert.DoesNotContain(environment.Keys, key => key.StartsWith("Bff__Legacy__", StringComparison.Ordinal));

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
