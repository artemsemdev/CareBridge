using System.Text.RegularExpressions;
using Aspire.Hosting.Azure;
using Microsoft.Extensions.Logging.Abstractions;

namespace CareBridge.AppHost.Tests;

/// <summary>
/// Passwordless access in Azure (#60), checked without Azure: the AppHost's publish model, and the Bicep in infra/azure
/// that <c>scripts/ci/verify-azure-infra.sh</c> keeps identical to what the AppHost generates. No container app, module
/// or parameter carries a password, an access key or the BFF's client secret; the client secret is a Key Vault
/// reference resolved with the BFF's managed identity.
/// </summary>
public sealed partial class AppHostAzurePublishTests
{
    [Fact]
    public async Task PublishModel_Bff_UsesEntraExternalId_WithTheClientSecretFromKeyVault()
    {
        var bff = await GetPublishedResourceAsync("bff");

        var environment = await GetEnvironmentAsync(bff);
        Assert.Equal("EntraExternalId", environment["Bff__IdentityProvider"]);
        Assert.Equal("{bff-oidc-authority.value}", environment["Bff__Authority"]);
        Assert.Equal("{bff-oidc-client-id.value}", environment["Bff__ClientId"]);
        Assert.Contains("keyvault", environment["Bff__ClientSecret"], StringComparison.Ordinal);
        Assert.Contains("bff-oidc-client-secret", environment["Bff__ClientSecret"], StringComparison.Ordinal);
        Assert.Equal("api://{entra-tenant-id.value}/{audience}/access_as_user", environment["Bff__ApiScopeTemplate"]);
        Assert.Equal("{bff-dataprotection-key.outputs.keyUri}", environment["Bff__DataProtection__KeyVaultKeyUri"]);
    }

    [Fact]
    public async Task PublishModel_HasNoSecretParameter_BesidesTheOnesAspireGenerates()
    {
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var appHost = await CreatePublishModelAsync(cancellationToken);

        // The BFF's client secret used to be the secret parameter bff-oidc-client-secret; now nothing a person types in
        // at deploy time is secret.
        var secrets = appHost.Resources.OfType<ParameterResource>().Where(parameter => parameter.Secret).Select(parameter => parameter.Name);
        Assert.DoesNotContain("bff-oidc-client-secret", secrets);
        Assert.DoesNotContain(appHost.Resources.OfType<ParameterResource>(), parameter => parameter.Secret && !IsLocalOnly(parameter.Name));
    }

    [Fact]
    public void Bicep_HasNoPasswordOrAccessKey()
    {
        foreach (var file in BicepFiles())
        {
            var text = File.ReadAllText(file);
            Assert.DoesNotMatch(CredentialPattern(), text);
            // No module takes a secret as a parameter.
            Assert.DoesNotContain("@secure()", text, StringComparison.Ordinal);

            // One key is read at deployment, by Azure and for Azure: the Container Apps environment sends its logs to Log
            // Analytics with the workspace's shared key (Aspire-generated). No app, job or output ever sees a key.
            var listKeys = ListKeysPattern().Matches(text).Select(match => match.Value.Trim()).ToList();
            if (Path.GetFileName(file) == "aca.bicep")
            {
                Assert.Equal(["sharedKey: logs.listKeys().primarySharedKey"], listKeys);
            }
            else
            {
                Assert.Empty(listKeys);
            }
        }
    }

    [Fact]
    public void Bicep_PostgreSql_AllowsMicrosoftEntraOnly_WithTheOperatorsGroupAsAdministrator()
    {
        var postgres = ReadBicep("postgres", "postgres.bicep");

        Assert.Contains("activeDirectoryAuth: 'Enabled'", postgres, StringComparison.Ordinal);
        Assert.Contains("passwordAuth: 'Disabled'", postgres, StringComparison.Ordinal);
        Assert.Contains("principalType: 'Group'", postgres, StringComparison.Ordinal);
        // The connection string the apps get names the host only: they sign in with their managed identities.
        Assert.Contains("output connectionString string = 'Host=${postgres.properties.fullyQualifiedDomainName}'", postgres, StringComparison.Ordinal);
    }

    [Fact]
    public void Bicep_ServiceBus_DisablesLocalAuthentication()
    {
        var messaging = ReadBicep("messaging", "messaging.bicep");

        Assert.Contains("disableLocalAuth: true", messaging, StringComparison.Ordinal);
        Assert.DoesNotContain("listKeys", messaging, StringComparison.Ordinal);
    }

    [Fact]
    public void Bicep_Bff_ReadsItsClientSecretFromKeyVault_WithItsOwnIdentity_AndKeepsOneKeyRing()
    {
        var bff = ReadBicep("bff", "bff.bicep");

        Assert.Contains("keyVaultUrl: keyvault_bff_oidc_client_secret.properties.secretUri", bff, StringComparison.Ordinal);
        Assert.Contains("identity: bff_identity_outputs_id", bff, StringComparison.Ordinal);
        Assert.DoesNotContain("bff_oidc_client_secret_value", bff, StringComparison.Ordinal);
        // The key ring lives in the BFF's database, wrapped with Key Vault; no second, platform-managed key ring.
        Assert.DoesNotContain("autoConfigureDataProtection", bff, StringComparison.Ordinal);

        var roles = ReadBicep("bff-roles-keyvault", "bff-roles-keyvault.bicep");
        Assert.Contains("4633458b-17de-408a-b874-0445c86b69e6", roles, StringComparison.Ordinal); // Key Vault Secrets User
        Assert.Contains("e147488a-f6f5-4113-8e2d-b22465e65bf6", roles, StringComparison.Ordinal); // Key Vault Crypto Service Encryption User
        Assert.DoesNotContain("00482a5a-887f-4fb3-b363-3b7fe8e74483", roles, StringComparison.Ordinal); // Key Vault Administrator

        var key = ReadBicep("bff-dataprotection-key", "bff-dataprotection-key.bicep");
        Assert.Contains("exportable: false", key, StringComparison.Ordinal);
    }

    [Fact]
    public async Task PublishModel_Migrator_IsAContainerAppsJob_AndTheBffIsNot()
    {
        var migrator = await GetPublishedResourceAsync("bff-migrator");
        var bff = await GetPublishedResourceAsync("bff");

        Assert.True(migrator.HasAnnotationOfType<AzureContainerAppJobCustomizationAnnotation>());
        Assert.False(bff.HasAnnotationOfType<AzureContainerAppJobCustomizationAnnotation>());
    }

    [Fact]
    public void Bicep_EveryMigrator_IsAManuallyTriggeredJob_ThatRunsOnceWithoutRetries()
    {
        // The deploy workflow runs these jobs before the apps get new revisions (#59). scripts/azure/run-migration-jobs.sh
        // finds them as the modules that declare a Microsoft.App/jobs resource, so every migrator must be one.
        var migrators = Directory.GetDirectories(InfraDirectory(), "*-migrator");
        Assert.NotEmpty(migrators);
        foreach (var directory in migrators)
        {
            var name = Path.GetFileName(directory);
            var job = ReadBicep(name, $"{name}.bicep");

            Assert.Contains($"resource {name.Replace('-', '_')} 'Microsoft.App/jobs@", job, StringComparison.Ordinal);
            Assert.DoesNotContain("Microsoft.App/containerApps@", job, StringComparison.Ordinal);
            Assert.Contains("triggerType: 'Manual'", job, StringComparison.Ordinal);
            Assert.Contains("replicaRetryLimit: 0", job, StringComparison.Ordinal);
            Assert.Contains("parallelism: 1", job, StringComparison.Ordinal);
            Assert.DoesNotContain("@secure()", job, StringComparison.Ordinal);
            Assert.DoesNotContain("secrets:", job, StringComparison.Ordinal);
            // It signs in to PostgreSQL with its own managed identity, never with a password.
            Assert.Contains($"value: {name.Replace('-', '_')}_identity_outputs_clientid", job, StringComparison.Ordinal);
        }
    }

    [Fact]
    public void Bicep_Bff_KeepsItsPreviousRevisionActive_ForARollback()
    {
        var bff = ReadBicep("bff", "bff.bicep");

        Assert.Contains("resource bff 'Microsoft.App/containerApps@", bff, StringComparison.Ordinal);
        Assert.Contains("activeRevisionsMode: 'Multiple'", bff, StringComparison.Ordinal);
    }

    private static bool IsLocalOnly(string parameterName) =>
        // Generated for the legacy stack, which never goes to Azure (ExcludeFromAzure in the AppHost). Keycloak and its
        // generated secrets are not in the publish model at all (Entra External ID replaces it, #203).
        parameterName.StartsWith("legacy-", StringComparison.Ordinal);

    [GeneratedRegex(@"Password\s*=|SharedAccessKey|AccountKey|connectionStrings?\s*:\s*'[^']*Key", RegexOptions.IgnoreCase)]
    private static partial Regex CredentialPattern();

    [GeneratedRegex(@"[^\n]*listKeys\([^\n]*")]
    private static partial Regex ListKeysPattern();

    private static string ReadBicep(string module, string file) => File.ReadAllText(Path.Combine(InfraDirectory(), module, file));

    private static string[] BicepFiles()
    {
        var files = Directory.GetFiles(InfraDirectory(), "*.bicep", SearchOption.AllDirectories);
        Assert.NotEmpty(files);
        return files;
    }

    private static string InfraDirectory()
    {
        var directory = new DirectoryInfo(AppContext.BaseDirectory);
        while (directory is not null && !File.Exists(Path.Combine(directory.FullName, "CareBridge.slnx")))
        {
            directory = directory.Parent;
        }

        Assert.NotNull(directory);
        return Path.Combine(directory.FullName, "infra", "azure");
    }

    private static Task<IDistributedApplicationTestingBuilder> CreatePublishModelAsync(CancellationToken cancellationToken) =>
        DistributedApplicationTestingBuilder.CreateAsync<Projects.CareBridge_AppHost>(
            ["--operation", "publish", "--publisher", "default", "--environment", "dev", "--output-path", Path.GetTempPath()],
            cancellationToken);

    private static async Task<IResource> GetPublishedResourceAsync(string name)
    {
        var appHost = await CreatePublishModelAsync(TestContext.Current.CancellationToken);
        Assert.True(appHost.ExecutionContext.IsPublishMode);
        return Assert.Single(appHost.Resources, resource => resource.Name == name);
    }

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
