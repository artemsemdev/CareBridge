using Azure.Core;
using CareBridge.BuildingBlocks.Data.Entra;
using CareBridge.SyntheticData.Api;
using CareBridge.SyntheticData.Identity;
using CareBridge.SyntheticData.Population;
using CareBridge.SyntheticData.Reset;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Options;

namespace CareBridge.SyntheticData;

/// <summary>Registers the generator in a host.</summary>
internal static class SyntheticDataHostingExtensions
{
    /// <summary>
    /// Adds the generator's settings (validated at start-up), its client credentials identity, one typed client per
    /// context API with a token for that API's scope inside ServiceDefaults' standard resilience handler and Aspire
    /// service discovery, the database reset, the run log and the <see cref="DemoPopulator"/>.
    /// </summary>
    /// <typeparam name="TBuilder">The host builder type.</typeparam>
    /// <param name="builder">The host builder, on which <c>AddServiceDefaults()</c> was called.</param>
    /// <returns>The same builder.</returns>
    public static TBuilder AddSyntheticData<TBuilder>(this TBuilder builder)
        where TBuilder : IHostApplicationBuilder
    {
        ArgumentNullException.ThrowIfNull(builder);
        var services = builder.Services;

        services.AddOptions<SyntheticDataOptions>()
            .BindConfiguration(SyntheticDataOptions.SectionName)
            .ValidateOnStart();
        services.TryAddEnumerable(ServiceDescriptor.Singleton<IValidateOptions<SyntheticDataOptions>, SyntheticDataOptionsValidator>());
        services.AddOptions<ClientCredentialsOptions>()
            .BindConfiguration(ClientCredentialsOptions.SectionName)
            .ValidateOnStart();
        services.TryAddEnumerable(ServiceDescriptor.Singleton<IValidateOptions<ClientCredentialsOptions>, ClientCredentialsOptionsValidator>());

        services.TryAddSingleton(TimeProvider.System);
        services.AddHttpClient(ClientCredentialsTokenClient.HttpClientName);
        services.TryAddSingleton<ClientCredentialsTokenClient>();
        AddApiClient<CareManagementClient>(services, settings => settings.CareManagement);
        AddApiClient<MonitoringClient>(services, settings => settings.Monitoring);
        AddApiClient<CoordinationClient>(services, settings => settings.Coordination);

        // PostgreSQL: a password locally, the job's managed identity in Azure.
        services.TryAddCareBridgeAzureCredential();
        services.TryAddSingleton(provider => new DemoDatabases(
            provider.GetRequiredService<IConfiguration>(),
            provider.GetRequiredService<TokenCredential>));
        services.TryAddSingleton<DemoDatabaseReset>();
        services.TryAddSingleton<DemoRunLog>();
        services.TryAddTransient<DemoPopulator>();
        return builder;
    }

    private static void AddApiClient<TClient>(IServiceCollection services, Func<SyntheticDataOptions, ContextApiOptions> api)
        where TClient : class
    {
        services.AddHttpClient<TClient>((provider, client) =>
                client.BaseAddress = api(provider.GetRequiredService<IOptions<SyntheticDataOptions>>().Value).BaseAddress)
            .AddHttpMessageHandler(provider => new ClientCredentialsHandler(
                provider.GetRequiredService<ClientCredentialsTokenClient>(),
                api(provider.GetRequiredService<IOptions<SyntheticDataOptions>>().Value).Scope!));
    }
}
