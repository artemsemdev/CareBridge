using CareBridge.DeviceSimulator.Identity;
using CareBridge.DeviceSimulator.Monitoring;
using CareBridge.DeviceSimulator.Simulation;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Options;

namespace CareBridge.DeviceSimulator;

/// <summary>Registers the device simulator in a host.</summary>
internal static class DeviceSimulatorHostingExtensions
{
    /// <summary>
    /// Adds the simulator's settings (validated at start-up), its client credentials identity, the typed
    /// <see cref="MonitoringClient"/> with the token handler inside ServiceDefaults' standard resilience handler and
    /// Aspire service discovery, its metrics and, unless <paramref name="addWorker"/> is false, the worker.
    /// </summary>
    /// <typeparam name="TBuilder">The host builder type.</typeparam>
    /// <param name="builder">The host builder, on which <c>AddServiceDefaults()</c> was called.</param>
    /// <param name="addWorker">Whether to run the <see cref="SimulationWorker"/>; the tests drive the client directly.</param>
    /// <returns>The same builder.</returns>
    public static TBuilder AddDeviceSimulator<TBuilder>(this TBuilder builder, bool addWorker = true)
        where TBuilder : IHostApplicationBuilder
    {
        ArgumentNullException.ThrowIfNull(builder);
        var services = builder.Services;

        services.AddOptions<DeviceSimulatorOptions>()
            .BindConfiguration(DeviceSimulatorOptions.SectionName)
            .ValidateOnStart();
        services.TryAddEnumerable(ServiceDescriptor.Singleton<IValidateOptions<DeviceSimulatorOptions>, DeviceSimulatorOptionsValidator>());
        services.AddOptions<ClientCredentialsOptions>()
            .BindConfiguration(ClientCredentialsOptions.SectionName)
            .ValidateOnStart();
        services.TryAddEnumerable(ServiceDescriptor.Singleton<IValidateOptions<ClientCredentialsOptions>, ClientCredentialsOptionsValidator>());

        services.TryAddSingleton(TimeProvider.System);
        services.AddHttpClient(ClientCredentialsTokenClient.HttpClientName);
        services.TryAddSingleton<ClientCredentialsTokenClient>();
        services.TryAddTransient<ClientCredentialsHandler>();
        services.AddHttpClient<MonitoringClient>((provider, client) =>
                client.BaseAddress = provider.GetRequiredService<IOptions<DeviceSimulatorOptions>>().Value.MonitoringBaseAddress)
            .AddHttpMessageHandler<ClientCredentialsHandler>();

        services.AddMetrics();
        services.TryAddSingleton<DeviceSimulatorMetrics>();
        if (addWorker)
        {
            services.AddHostedService<SimulationWorker>();
        }

        return builder;
    }
}
