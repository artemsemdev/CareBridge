using Aspire.Hosting;
using Aspire.Hosting.ApplicationModel;
using Aspire.Hosting.Testing;
using CareBridge.Hosting;

namespace Identity.Integration.Tests;

/// <summary>
/// <c>WithCareBridgeIdentity</c> gives a v2 service exactly the trust settings the security building block requires:
/// the local realm in run mode (#50) and Entra External ID when published (#203). Builds the application model only;
/// nothing starts, so no Docker is needed.
/// </summary>
public sealed class IdentityHostingTests
{
    private static readonly Uri BffUrl = new("https://localhost:7100");

    [Fact]
    public async Task WithCareBridgeIdentity_PassesAuthorityAudienceAndAuthorizedParty()
    {
        using var builder = DistributedApplicationTestingBuilder.Create();
        var identity = builder.AddCareBridgeKeycloak(Path.Combine(AppContext.BaseDirectory, "carebridge-realm.json"), BffUrl);
        var service = builder.AddContainer("care-management", "mcr.microsoft.com/dotnet/aspnet")
            .WithCareBridgeIdentity(identity, "carebridge-care-management");

        var environment = await EnvironmentOfAsync(service.Resource);

        environment.ShouldSatisfyAllConditions(
            () => environment["CareBridge__Security__Authority"].ShouldBe("{keycloak.bindings.http.url}/realms/carebridge"),
            () => environment["CareBridge__Security__Audience"].ShouldBe("carebridge-care-management"),
            () => environment["CareBridge__Security__AuthorizedParty"].ShouldBe(CareBridgeIdentityHostingExtensions.BffClientId),
            () => environment["CareBridge__Security__AllowHttpMetadata"].ShouldBe("true"));
        service.Resource.Annotations.OfType<WaitAnnotation>().ShouldContain(wait => wait.Resource == identity.Keycloak.Resource);
    }

    [Fact]
    public void WithCareBridgeIdentity_AudienceNotInTheRealm_IsRejected()
    {
        using var builder = DistributedApplicationTestingBuilder.Create();
        var identity = builder.AddCareBridgeKeycloak(Path.Combine(AppContext.BaseDirectory, "carebridge-realm.json"), BffUrl);
        var service = builder.AddContainer("template-check", "mcr.microsoft.com/dotnet/aspnet");

        var exception = Should.Throw<ArgumentException>(() => service.WithCareBridgeIdentity(identity, "carebridge-template-check"));

        exception.Message.ShouldContain("infra/keycloak/carebridge-realm.json");
    }

    [Fact]
    public async Task EntraExternalId_ConfigureContextApi_PassesAuthorityIssuerClientIdAndBff_ForAnyRealmContext()
    {
        // Publish mode (#203). A future context gets the same with its one WithCareBridgeIdentity call: here monitoring,
        // which gets its own parameter monitoring-api-client-id.
        using var builder = DistributedApplicationTestingBuilder.Create();
        var identity = builder.AddCareBridgeEntraExternalId();
        var service = identity.ConfigureContextApi(builder.AddContainer("monitoring", "mcr.microsoft.com/dotnet/aspnet"), "monitoring");

        var environment = await EnvironmentOfAsync(service.Resource);

        environment.ShouldSatisfyAllConditions(
            () => environment["CareBridge__Security__Authority"].ShouldBe("{bff-oidc-authority.value}"),
            () => environment["CareBridge__Security__Issuer"].ShouldBe("https://{entra-tenant-id.value}.ciamlogin.com/{entra-tenant-id.value}/v2.0"),
            () => environment["CareBridge__Security__Audience"].ShouldBe("{monitoring-api-client-id.value}"),
            () => environment["CareBridge__Security__AuthorizedParty"].ShouldBe("{bff-oidc-client-id.value}"),
            () => environment["CareBridge__Security__AllowHttpMetadata"].ShouldBe("false"));
        builder.Resources.OfType<ParameterResource>().Select(parameter => parameter.Name).ShouldBe(
            ["bff-oidc-authority", "bff-oidc-client-id", "entra-tenant-id", "monitoring-api-client-id"],
            ignoreOrder: true);
        builder.Resources.OfType<ParameterResource>().ShouldAllBe(parameter => !parameter.Secret);
        service.Resource.Annotations.OfType<WaitAnnotation>().ShouldBeEmpty();
    }

    [Fact]
    public void EntraExternalId_ContextWithoutARealmAudience_IsRejected()
    {
        // setup-entra.ps1 registers an API only for the realm's audiences, so no client ID could exist for this one.
        using var builder = DistributedApplicationTestingBuilder.Create();
        var identity = builder.AddCareBridgeEntraExternalId();
        var service = builder.AddContainer("template-check", "mcr.microsoft.com/dotnet/aspnet");

        var exception = Should.Throw<ArgumentException>(() => identity.ConfigureContextApi(service, "template-check"));

        exception.Message.ShouldContain("infra/keycloak/carebridge-realm.json");
        builder.Resources.ShouldNotContain(resource => resource.Name == "template-check-api-client-id");
    }

    [Fact]
    public async Task WithCareBridgeClientCredentials_PassesAuthorityClientIdAndTheGeneratedSecret()
    {
        // #73: the device simulator's identity. The secret is a generated secret parameter that Keycloak imports too.
        using var builder = DistributedApplicationTestingBuilder.Create();
        var identity = builder.AddCareBridgeKeycloak(Path.Combine(AppContext.BaseDirectory, "carebridge-realm.json"), BffUrl);
        var simulator = builder.AddContainer("device-simulator", "mcr.microsoft.com/dotnet/aspnet")
            .WithCareBridgeClientCredentials(identity, CareBridgeIdentityHostingExtensions.DeviceSimulatorClientId);

        var environment = await EnvironmentOfAsync(simulator.Resource);
        var keycloak = await EnvironmentOfAsync(identity.Keycloak.Resource);

        environment.ShouldSatisfyAllConditions(
            () => environment["CareBridge__ClientCredentials__Authority"].ShouldBe("{keycloak.bindings.http.url}/realms/carebridge"),
            () => environment["CareBridge__ClientCredentials__ClientId"].ShouldBe("carebridge-device-simulator"),
            () => environment["CareBridge__ClientCredentials__ClientSecret"].ShouldBe("{keycloak-device-simulator-secret.value}"),
            () => environment["CareBridge__ClientCredentials__AllowHttpMetadata"].ShouldBe("true"),
            () => keycloak["CAREBRIDGE_DEVICE_SIMULATOR_CLIENT_SECRET"].ShouldBe("{keycloak-device-simulator-secret.value}"));
        identity.MachineClientSecrets[CareBridgeIdentityHostingExtensions.DeviceSimulatorClientId].Resource.Secret.ShouldBeTrue();
        simulator.Resource.Annotations.OfType<WaitAnnotation>().ShouldContain(wait => wait.Resource == identity.Keycloak.Resource);
    }

    [Fact]
    public void WithCareBridgeClientCredentials_UnknownClient_IsRejected()
    {
        using var builder = DistributedApplicationTestingBuilder.Create();
        var identity = builder.AddCareBridgeKeycloak(Path.Combine(AppContext.BaseDirectory, "carebridge-realm.json"), BffUrl);
        var service = builder.AddContainer("another-client", "mcr.microsoft.com/dotnet/aspnet");

        var exception = Should.Throw<ArgumentException>(() => service.WithCareBridgeClientCredentials(identity, CareBridgeIdentityHostingExtensions.BffClientId));

        exception.Message.ShouldContain("not a machine client");
    }

    [Fact]
    public async Task TrustMachineClient_ItsOwnContext_AddsTheClientToTheTrustedMachineClients()
    {
        using var builder = DistributedApplicationTestingBuilder.Create();
        var api = builder.AddContainer("monitoring", "mcr.microsoft.com/dotnet/aspnet")
            .TrustMachineClient("monitoring", CareBridgeIdentityHostingExtensions.DeviceSimulatorClientId);

        var environment = await EnvironmentOfAsync(api.Resource);

        environment["CareBridge__Security__MachineClients__0"].ShouldBe("carebridge-device-simulator");
    }

    [Fact]
    public void TrustMachineClient_AnotherContext_IsRejected()
    {
        // The realm issues the simulator's tokens for carebridge-monitoring only: care management would never get one.
        using var builder = DistributedApplicationTestingBuilder.Create();
        var api = builder.AddContainer("care-management", "mcr.microsoft.com/dotnet/aspnet");

        var exception = Should.Throw<ArgumentException>(
            () => api.TrustMachineClient("care-management", CareBridgeIdentityHostingExtensions.DeviceSimulatorClientId));

        exception.Message.ShouldContain("carebridge-monitoring");
    }

    [Fact]
    public void MachineClients_AreClientsOfTheRealmFileWithTheirSecretVariable()
    {
        var realm = System.Text.Json.JsonElement.Parse(File.ReadAllText(Path.Combine(AppContext.BaseDirectory, "carebridge-realm.json")));
        var clients = realm.GetProperty("clients").EnumerateArray()
            .ToDictionary(client => client.GetProperty("clientId").GetString()!, StringComparer.Ordinal);

        foreach (var machineClient in CareBridgeIdentityHostingExtensions.MachineClients)
        {
            var client = clients[machineClient.ClientId];
            client.GetProperty("secret").GetString().ShouldBe($"${{{machineClient.SecretVariable}}}");
            client.GetProperty("serviceAccountsEnabled").GetBoolean().ShouldBeTrue();
            client.GetProperty("standardFlowEnabled").GetBoolean().ShouldBeFalse();
            client.GetProperty("directAccessGrantsEnabled").GetBoolean().ShouldBeFalse();
            client.GetProperty("fullScopeAllowed").GetBoolean().ShouldBeFalse();

            // One audience: its client scope is a default one. Several (#99): optional ones, requested one at a time, so no
            // token is ever good for two contexts. Keycloak's own "basic" scope (the sub claim) is a default one of both.
            var scopes = client.GetProperty(machineClient.Audiences.Count == 1 ? "defaultClientScopes" : "optionalClientScopes")
                .EnumerateArray().Select(scope => scope.GetString()).Where(scope => scope != "basic");
            scopes.ShouldBe(machineClient.Audiences, ignoreOrder: true);
            if (machineClient.Audiences.Count > 1)
            {
                client.GetProperty("defaultClientScopes").EnumerateArray().Select(scope => scope.GetString())
                    .ShouldBe(["basic"]);
            }
        }
    }

    [Fact]
    public async Task TrustMachineClient_TwoClientsOfOneContext_TakeTheirOwnIndexes()
    {
        // Monitoring trusts the device simulator (#73) and the synthetic data generator (#99); care management only the
        // generator, at index 0.
        using var builder = DistributedApplicationTestingBuilder.Create();
        var monitoring = builder.AddContainer("monitoring", "mcr.microsoft.com/dotnet/aspnet")
            .TrustMachineClient("monitoring", CareBridgeIdentityHostingExtensions.SyntheticDataClientId)
            .TrustMachineClient("monitoring", CareBridgeIdentityHostingExtensions.DeviceSimulatorClientId);
        var careManagement = builder.AddContainer("care-management", "mcr.microsoft.com/dotnet/aspnet")
            .TrustMachineClient("care-management", CareBridgeIdentityHostingExtensions.SyntheticDataClientId);

        var monitoringEnvironment = await EnvironmentOfAsync(monitoring.Resource);
        var careManagementEnvironment = await EnvironmentOfAsync(careManagement.Resource);

        monitoringEnvironment.ShouldSatisfyAllConditions(
            () => monitoringEnvironment["CareBridge__Security__MachineClients__0"].ShouldBe("carebridge-device-simulator"),
            () => monitoringEnvironment["CareBridge__Security__MachineClients__1"].ShouldBe("carebridge-synthetic-data"));
        careManagementEnvironment["CareBridge__Security__MachineClients__0"].ShouldBe("carebridge-synthetic-data");
    }

    [Fact]
    public void TrustMachineClient_SyntheticDataOutsideItsAudiences_IsRejected()
    {
        using var builder = DistributedApplicationTestingBuilder.Create();
        var api = builder.AddContainer("audit", "mcr.microsoft.com/dotnet/aspnet");

        var exception = Should.Throw<ArgumentException>(
            () => api.TrustMachineClient("audit", CareBridgeIdentityHostingExtensions.SyntheticDataClientId));

        exception.Message.ShouldContain("carebridge-audit");
    }

    [Theory]
    [InlineData("care-management", "carebridge-care-management")]
    [InlineData("monitoring", "carebridge-monitoring")]
    public void AudienceFor_ContextName_IsAKnownAudience(string context, string audience)
    {
        CareBridgeIdentityHostingExtensions.AudienceFor(context).ShouldBe(audience);
        CareBridgeIdentityHostingExtensions.Audiences.ShouldContain(audience);
    }

    private static async Task<Dictionary<string, string>> EnvironmentOfAsync(IResourceWithEnvironment resource)
    {
        // Publish mode renders endpoint references as manifest expressions instead of waiting for allocated ports.
        var context = new EnvironmentCallbackContext(new DistributedApplicationExecutionContext(DistributedApplicationOperation.Publish));
        foreach (var callback in resource.Annotations.OfType<EnvironmentCallbackAnnotation>())
        {
            await callback.Callback(context);
        }

        var values = new Dictionary<string, string>(StringComparer.Ordinal);
        foreach (var (name, value) in context.EnvironmentVariables)
        {
            values[name] = value switch
            {
                string text => text,
                IManifestExpressionProvider expression => expression.ValueExpression,
                _ => value.ToString() ?? string.Empty,
            };
        }

        return values;
    }
}
