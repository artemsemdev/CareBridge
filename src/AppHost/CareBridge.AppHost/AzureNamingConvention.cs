using Azure.Provisioning;
using Azure.Provisioning.AppContainers;
using Azure.Provisioning.ApplicationInsights;
using Azure.Provisioning.ContainerRegistry;
using Azure.Provisioning.Expressions;
using Azure.Provisioning.KeyVault;
using Azure.Provisioning.OperationalInsights;
using Azure.Provisioning.PostgreSql;
using Azure.Provisioning.Primitives;
using Azure.Provisioning.Roles;
using Azure.Provisioning.ServiceBus;

namespace CareBridge.AppHost;

/// <summary>
/// Applies the CareBridge naming convention and tags to every Azure resource that <c>aspire publish</c> generates,
/// including the ones Aspire adds on its own (registry, identities). Registered as the first Azure.Provisioning
/// infrastructure resolver, so it runs before Aspire's default naming (docs/deployment/azure.md, "Naming and tags").
/// </summary>
/// <remarks>
/// <list type="bullet">
/// <item><description>
/// Names are <c>cb-&lt;env&gt;-&lt;type&gt;</c> with the Cloud Adoption Framework abbreviation as the type, for example
/// <c>cb-dev-cae</c>. Names that must be globally unique (Key Vault, PostgreSQL, Service Bus, Container Registry) end with
/// a six-character token derived from the resource group ID, for example <c>cb-dev-kv-4f7k2m</c>; the registry allows
/// letters and digits only (<c>cbdevcr4f7k2m</c>). Resources this convention does not list keep Aspire's names.
/// </description></item>
/// <item><description>
/// Tags: <c>app</c>, <c>env</c>, <c>owner</c> and <c>cost-center</c> are added to the tags Aspire sets (such as
/// <c>aspire-resource-name</c>). A module whose resources take their tags from a <c>tags</c> parameter gets them as
/// that parameter's default value.
/// </description></item>
/// </list>
/// </remarks>
internal sealed class AzureNamingConvention(AzureLandingZoneOptions options) : InfrastructureResolver
{
    private const int TokenLength = 6;

    /// <inheritdoc />
    public override IEnumerable<Provisionable> ResolveResources(IEnumerable<Provisionable> resources, ProvisioningBuildOptions buildOptions)
    {
        ArgumentNullException.ThrowIfNull(resources);

        foreach (var resource in resources)
        {
            // A module's 'tags' parameter (the Container Apps environment module, for example) defaults to the tags.
            if (resource is ProvisioningParameter { BicepIdentifier: "tags" } tagsParameter)
            {
                tagsParameter.Value = TagDictionary();
            }

            yield return resource;
        }
    }

    /// <inheritdoc />
    public override void ResolveProperties(ProvisionableConstruct construct, ProvisioningBuildOptions buildOptions)
    {
        if (construct is not ProvisionableResource resource || resource.IsExistingResource)
        {
            return;
        }

        AddTags(resource);

        switch (resource)
        {
            case ContainerAppManagedEnvironment environment:
                environment.Name = Name("cae");
                break;
            case OperationalInsightsWorkspace workspace:
                workspace.Name = Name("log");
                break;
            case ApplicationInsightsComponent component:
                component.Name = Name("appi");
                break;
            case UserAssignedIdentity identity:
                identity.Name = Name($"id-{IdentitySuffix(identity.BicepIdentifier)}");
                break;
            case KeyVaultService vault:
                vault.Name = UniqueName("kv");
                break;
            case PostgreSqlFlexibleServer server:
                server.Name = UniqueName("psql");
                break;
            case ServiceBusNamespace serviceBus:
                serviceBus.Name = UniqueName("sbns");
                break;
            case ContainerRegistryService registry:
                // Registry names allow letters and digits only.
                registry.Name = BicepFunction.Interpolate(
                    $"{AzureLandingZoneOptions.NamePrefix}{options.Environment}cr{Token()}");
                break;
        }
    }

    private string Name(string type) => $"{AzureLandingZoneOptions.NamePrefix}-{options.Environment}-{type}";

    private BicepValue<string> UniqueName(string type) => BicepFunction.Interpolate($"{Name(type)}-{Token()}");

    // take(uniqueString(resourceGroup().id), 6): stable per resource group, different in every subscription.
    private static BicepValue<string> Token() =>
        BicepFunction.Take(BicepFunction.GetUniqueString(BicepFunction.GetResourceGroup().Id), TokenLength);

    // "aca_mi" -> "aca", "bff_identity" -> "bff", "migrator_job_identity" -> "migrator-job".
    private static string IdentitySuffix(string bicepIdentifier)
    {
        var name = bicepIdentifier;
        foreach (var suffix in new[] { "_identity", "_mi" })
        {
            if (name.EndsWith(suffix, StringComparison.Ordinal))
            {
                name = name[..^suffix.Length];
                break;
            }
        }

        return name.Replace('_', '-').ToLowerInvariant();
    }

    private void AddTags(ProvisionableResource resource)
    {
        if (!resource.ProvisionableProperties.TryGetValue("Tags", out var property) ||
            property is not BicepDictionary<string> tags ||
            ((IBicepValue)tags).Kind == BicepValueKind.Expression)
        {
            // No tags, or tags bound to a parameter, which ResolveResources gives a default.
            return;
        }

        foreach (var (key, value) in options.Tags)
        {
            tags[key] = value;
        }
    }

    private BicepDictionary<string> TagDictionary()
    {
        var tags = new BicepDictionary<string>();
        foreach (var (key, value) in options.Tags)
        {
            tags[key] = value;
        }

        return tags;
    }
}
