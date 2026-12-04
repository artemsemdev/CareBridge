using System.Text.RegularExpressions;
using Aspire.Hosting.Azure;
using Microsoft.Extensions.Logging.Abstractions;

namespace CareBridge.AppHost.Tests;

/// <summary>
/// The Coordination context in the AppHost model (#77): its database, migrator and API (AddCareBridgeContext), its
/// messaging (the topics it publishes to and its subscription on monitoring's alert-raised) and identity (Keycloak in run
/// mode, Entra External ID when published, #203), and its route through the BFF. Builds the model without starting it,
/// so no Docker.
/// </summary>
public sealed class AppHostCoordinationModelTests
{
    [Fact]
    public async Task Coordination_HasItsDatabase_AndTheApiStartsAfterItsMigratorHasFinished()
    {
        var appHost = await CreateRunModelAsync();

        var api = Assert.Single(appHost.Resources, resource => resource.Name == "coordination");
        var migrator = Assert.Single(appHost.Resources, resource => resource.Name == "coordination-migrator");
        Assert.Single(appHost.Resources, resource => resource.Name == "coordination-db");

        Assert.Contains(api.Annotations.OfType<WaitAnnotation>(), wait => wait.Resource == migrator && wait.WaitType == WaitType.WaitForCompletion);
        Assert.Contains("ConnectionStrings__coordination-db", (await GetEnvironmentAsync(api)).Keys);
        Assert.Contains("ConnectionStrings__coordination-db", (await GetEnvironmentAsync(migrator)).Keys);
    }

    [Fact]
    public async Task Coordination_Api_UsesTheServiceBus_AndTrustsTheRealmForItsOwnAudience()
    {
        var appHost = await CreateRunModelAsync();

        var environment = await GetEnvironmentAsync(Assert.Single(appHost.Resources, resource => resource.Name == "coordination"));

        Assert.Contains("ConnectionStrings__messaging", environment.Keys);
        Assert.Contains("keycloak", environment["CareBridge__Security__Authority"], StringComparison.Ordinal);
        Assert.Equal("carebridge-coordination", environment["CareBridge__Security__Audience"]);
        Assert.Equal("carebridge-bff", environment["CareBridge__Security__AuthorizedParty"]);
        Assert.Equal("true", environment["CareBridge__Security__AllowHttpMetadata"]);
        // Keycloak's issuer is its authority; the security building block takes it from the discovery document.
        Assert.DoesNotContain("CareBridge__Security__Issuer", environment.Keys);
        // No Entra parameter exists in run mode.
        Assert.DoesNotContain(appHost.Resources, resource => resource.Name == "coordination-api-client-id");
    }

    [Theory]
    [InlineData("carebridge.coordination.task-created.v1", "audit,bff,insights")]
    [InlineData("carebridge.coordination.task-assigned.v1", "audit,bff,insights")]
    [InlineData("carebridge.coordination.task-status-changed.v1", "audit,bff,insights")]
    [InlineData("carebridge.coordination.task-completed.v1", "audit,care-management,insights")]
    [InlineData("carebridge.coordination.appointment-booked.v1", "audit,insights")]
    [InlineData("carebridge.coordination.appointment-status-changed.v1", "audit,insights")]
    [InlineData("carebridge.coordination.appointment-completed.v1", "audit,care-management,insights")]
    [InlineData("carebridge.coordination.appointment-missed.v1", "audit,insights")]
    [InlineData("carebridge.monitoring.alert-raised.v1", "audit,bff,coordination,insights,notifications")]
    public async Task Messaging_HasATopicPerCoordinationEvent_WithItsSubscriptions(string topicName, string subscriptions)
    {
        var appHost = await CreateRunModelAsync();

        var topic = Assert.Single(appHost.Resources.OfType<AzureServiceBusTopicResource>(), resource => resource.TopicName == topicName);

        Assert.Equal(
            subscriptions.Split(','),
            appHost.Resources.OfType<AzureServiceBusSubscriptionResource>()
                .Where(subscription => subscription.Parent == topic)
                .Select(subscription => subscription.SubscriptionName)
                .Order(StringComparer.Ordinal));
    }

    [Fact]
    public async Task Messaging_CoordinationSubscribesToAlertRaised_AndToNoOtherEvent()
    {
        // #77: coordination creates a follow-up task from monitoring's alert-raised, through its own subscription
        // ("coordination", the name Coordination.Api listens on); it consumes no other event yet.
        var appHost = await CreateRunModelAsync();

        var coordinationTopics = appHost.Resources.OfType<AzureServiceBusSubscriptionResource>()
            .Where(subscription => subscription.SubscriptionName == "coordination")
            .Select(subscription => subscription.Parent.TopicName);

        Assert.Equal(["carebridge.monitoring.alert-raised.v1"], coordinationTopics);
    }

    [Fact]
    public async Task Bff_RoutesCoordination_WithATokenForItsAudience()
    {
        var appHost = await CreateRunModelAsync();

        var environment = await GetEnvironmentAsync(Assert.Single(appHost.Resources, resource => resource.Name == "bff"));

        Assert.Equal("carebridge-coordination", environment["Bff__Contexts__coordination__Audience"]);
        Assert.Contains(environment.Keys, key => key.StartsWith("services__coordination__", StringComparison.Ordinal));
    }

    [Fact]
    public async Task PublishModel_Coordination_HasNoKeycloakReference_AndItsMigratorIsAContainerAppsJob()
    {
        await using var appHost = await CreatePublishModelAsync();

        var api = Assert.Single(appHost.Resources, resource => resource.Name == "coordination");
        var migrator = Assert.Single(appHost.Resources, resource => resource.Name == "coordination-migrator");

        // Keycloak is not in the publish model at all: Entra External ID replaces it in Azure.
        Assert.DoesNotContain(appHost.Resources, resource => resource.Name == "keycloak");
        Assert.DoesNotContain(await GetEnvironmentAsync(api), variable => variable.Value.Contains("keycloak", StringComparison.Ordinal));
        Assert.True(migrator.HasAnnotationOfType<AzureContainerAppJobCustomizationAnnotation>());
        Assert.False(api.HasAnnotationOfType<AzureContainerAppJobCustomizationAnnotation>());
    }

    [Fact]
    public async Task PublishModel_Coordination_Api_TrustsEntraExternalId_ForItsOwnClientId_AndTheBffOnly()
    {
        // #203: the complete CareBridge:Security configuration the security building block requires, from the parameters
        // infra/entra/setup-entra.ps1 prints. Without it the API would refuse to start in Azure.
        await using var appHost = await CreatePublishModelAsync();

        var environment = await GetEnvironmentAsync(Assert.Single(appHost.Resources, resource => resource.Name == "coordination"));

        // The discovery document and signing keys: the tenant's authority, the same parameter the BFF signs in with.
        Assert.Equal("{bff-oidc-authority.value}", environment["CareBridge__Security__Authority"]);
        // The only accepted iss: https://<tenant ID>.ciamlogin.com/<tenant ID>/v2.0.
        Assert.Equal(
            "https://{entra-tenant-id.value}.ciamlogin.com/{entra-tenant-id.value}/v2.0",
            environment["CareBridge__Security__Issuer"]);
        // aud: the API app registration's client ID (v2 tokens), a parameter of its own.
        Assert.Equal("{coordination-api-client-id.value}", environment["CareBridge__Security__Audience"]);
        // azp: the BFF app registration's client ID.
        Assert.Equal("{bff-oidc-client-id.value}", environment["CareBridge__Security__AuthorizedParty"]);
        Assert.Equal("false", environment["CareBridge__Security__AllowHttpMetadata"]);

        // Every value is a plain, non-secret deployment parameter; the client ID has no default, so a deployment without
        // it fails instead of publishing an API that cannot start.
        var clientId = Assert.IsType<ParameterResource>(
            Assert.Single(appHost.Resources, resource => resource.Name == "coordination-api-client-id"));
        Assert.False(clientId.Secret);
        Assert.Null(clientId.Default);
        Assert.All(
            appHost.Resources.OfType<ParameterResource>().Where(parameter => parameter.Name is "bff-oidc-authority" or "bff-oidc-client-id" or "entra-tenant-id"),
            parameter => Assert.False(parameter.Secret));
    }

    [Fact]
    public void Bicep_Coordination_ContainerApp_HasTheEntraSettings_FromDeploymentParameters()
    {
        // infra/azure is what the AppHost generates (scripts/ci/verify-azure-infra.sh). aspire deploy fills the module's
        // parameters from the Aspire parameters, which scripts/azure/deploy.sh sets from the CAREBRIDGE_* variables.
        var api = File.ReadAllText(Path.Combine(RepositoryRoot(), "infra", "azure", "coordination", "coordination.bicep"));

        foreach (var parameter in new[] { "bff_oidc_authority_value", "entra_tenant_id_value", "coordination_api_client_id_value", "bff_oidc_client_id_value" })
        {
            Assert.Contains($"param {parameter} string", api, StringComparison.Ordinal);
        }

        Assert.Matches(Setting("Authority", "bff_oidc_authority_value"), api);
        Assert.Matches(Setting("Issuer", Regex.Escape("'https://${entra_tenant_id_value}.ciamlogin.com/${entra_tenant_id_value}/v2.0'")), api);
        Assert.Matches(Setting("Audience", "coordination_api_client_id_value"), api);
        Assert.Matches(Setting("AuthorizedParty", "bff_oidc_client_id_value"), api);
        Assert.Matches(Setting("AllowHttpMetadata", "'false'"), api);
        Assert.DoesNotContain("@secure()", api, StringComparison.Ordinal);

        static Regex Setting(string name, string value) =>
            new($@"name: 'CareBridge__Security__{name}'\s+value: {value}\s", RegexOptions.None, TimeSpan.FromSeconds(1));
    }

    private static Task<IDistributedApplicationTestingBuilder> CreatePublishModelAsync() =>
        DistributedApplicationTestingBuilder.CreateAsync<Projects.CareBridge_AppHost>(
            ["--operation", "publish", "--publisher", "default", "--environment", "dev", "--output-path", Path.GetTempPath()],
            TestContext.Current.CancellationToken);

    private static string RepositoryRoot()
    {
        var directory = new DirectoryInfo(AppContext.BaseDirectory);
        while (directory is not null && !File.Exists(Path.Combine(directory.FullName, "CareBridge.slnx")))
        {
            directory = directory.Parent;
        }

        Assert.NotNull(directory);
        return directory.FullName;
    }

    private static Task<IDistributedApplicationTestingBuilder> CreateRunModelAsync() =>
        DistributedApplicationTestingBuilder.CreateAsync<Projects.CareBridge_AppHost>(
            ["--AppHost:IncludeLegacy=false", "--AppHost:IncludeWeb=false"],
            TestContext.Current.CancellationToken);

    // The publish operation renders references as expressions ({keycloak.bindings.http.url}, {coordination-db.connectionString})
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
