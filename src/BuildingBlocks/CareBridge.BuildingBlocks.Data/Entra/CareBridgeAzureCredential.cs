using Azure.Core;
using Azure.Identity;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Hosting;

namespace CareBridge.BuildingBlocks.Data.Entra;

/// <summary>
/// The one Microsoft Entra credential of a CareBridge host (#60): the app's user-assigned managed identity in Azure
/// Container Apps, the developer's own sign-in elsewhere. PostgreSQL, Service Bus and Key Vault all use it, and only
/// when their configuration has no secret, so a local <c>aspire run</c> never creates it.
/// </summary>
/// <remarks>
/// Aspire sets <c>AZURE_CLIENT_ID</c> (the client ID of the app's identity) and
/// <c>AZURE_TOKEN_CREDENTIALS=ManagedIdentityCredential</c> on every container app it deploys. Tests replace the
/// credential by registering their own <see cref="TokenCredential"/> instance before the building blocks are added.
/// </remarks>
public static class CareBridgeAzureCredential
{
    /// <summary>The setting that holds the client ID of the app's user-assigned managed identity.</summary>
    public const string ClientIdSetting = "AZURE_CLIENT_ID";

    /// <summary>
    /// Creates the credential: the user-assigned managed identity named by <see cref="ClientIdSetting"/> when it is set
    /// (Azure), otherwise <see cref="DefaultAzureCredential"/> without its interactive and managed identity sources, for
    /// a developer who runs a host against Azure resources with <c>az login</c>. Creating it makes no network call.
    /// </summary>
    /// <param name="configuration">The configuration; environment variables included.</param>
    /// <returns>The credential.</returns>
    public static TokenCredential Create(IConfiguration configuration)
    {
        ArgumentNullException.ThrowIfNull(configuration);

        var clientId = configuration[ClientIdSetting];
        if (!string.IsNullOrWhiteSpace(clientId))
        {
            return new ManagedIdentityCredential(ManagedIdentityId.FromUserAssignedClientId(clientId));
        }

        return new DefaultAzureCredential(new DefaultAzureCredentialOptions
        {
            ExcludeInteractiveBrowserCredential = true,
            ExcludeManagedIdentityCredential = true,
            ExcludeWorkloadIdentityCredential = true,
        });
    }

    /// <summary>
    /// Registers the host's <see cref="TokenCredential"/> unless one is registered already; it is created on first use.
    /// </summary>
    /// <param name="services">The host's services.</param>
    /// <returns>The same services.</returns>
    public static IServiceCollection TryAddCareBridgeAzureCredential(this IServiceCollection services)
    {
        ArgumentNullException.ThrowIfNull(services);

        services.TryAddSingleton(provider => Create(provider.GetRequiredService<IConfiguration>()));
        return services;
    }

    /// <summary>
    /// Gets the host's <see cref="TokenCredential"/> while the host is being configured, for components that need the
    /// instance before the service provider exists (the Wolverine Service Bus transport). A registered instance is
    /// returned as it is; otherwise one is created and registered in place of any factory registration, so the host
    /// keeps exactly one credential.
    /// </summary>
    /// <param name="builder">The host builder.</param>
    /// <returns>The credential.</returns>
    public static TokenCredential GetOrAddCareBridgeAzureCredential(this IHostApplicationBuilder builder)
    {
        ArgumentNullException.ThrowIfNull(builder);

        var descriptors = builder.Services
            .Where(descriptor => descriptor.ServiceType == typeof(TokenCredential) && !descriptor.IsKeyedService)
            .ToList();
        if (descriptors.LastOrDefault()?.ImplementationInstance is TokenCredential registered)
        {
            return registered;
        }

        var credential = Create(builder.Configuration);
        foreach (var descriptor in descriptors)
        {
            builder.Services.Remove(descriptor);
        }

        builder.Services.AddSingleton(credential);
        return credential;
    }
}
