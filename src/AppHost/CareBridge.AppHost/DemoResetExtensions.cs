using Aspire.Hosting.ApplicationModel;
using Aspire.Hosting.Azure;
using Aspire.Hosting.Dotnet;
using Azure.Provisioning.AppContainers;
using Azure.Provisioning.KeyVault;
using CareBridge.Hosting;
using Microsoft.Extensions.DependencyInjection;

namespace CareBridge.AppHost;

/// <summary>
/// The synthetic data generator and demo reset (#99, tools/SyntheticData): empties the demo data of every context
/// database and populates a deterministic synthetic caseload through the care management, monitoring and coordination
/// APIs with its own client credentials identity. Manual only: a dashboard command locally, a manually triggered
/// Container Apps job in Azure.
/// </summary>
internal static class DemoResetExtensions
{
    /// <summary>The resource name, and the job's in Azure.</summary>
    public const string ResourceName = "demo-reset";

    /// <summary>The name of the dashboard command that runs it.</summary>
    public const string ResetCommandName = "reset-demo-data";

    /// <summary>The coordinator the generator assigns tasks to in the local realm: Cora's subject.</summary>
    public const string LocalCoordinatorSubject = "synthetic-persona-cora";

    /// <summary>The parameter with the generator's app registration client ID in Entra External ID.</summary>
    public const string ClientIdParameterName = "synthetic-data-client-id";

    /// <summary>The Key Vault secret with the generator's client secret in Azure (written by hand, infra/entra/README.md).</summary>
    public const string ClientSecretName = "synthetic-data-client-secret";

    /// <summary>The <c>Maximum Pool Size</c> of the generator's pool on each database: it uses one connection at a time.</summary>
    public const int MaxPoolSize = 1;

    /// <summary>How long one run of the job may take in Azure, in seconds.</summary>
    public const int JobTimeoutSeconds = 1800;

    /// <summary>The contexts whose APIs it calls and which trust its client.</summary>
    private static readonly string[] ApiContexts = ["care-management", "monitoring", "coordination"];

    /// <summary>
    /// Adds the generator. It references the three APIs it calls (service discovery), every context database and the BFF's
    /// (the reset empties the first, the run is recorded in the second, for <c>GET /bff/demo/status</c>), and the three
    /// APIs trust its client besides the BFF (<c>CareBridge:Security:MachineClients</c>).
    /// </summary>
    /// <remarks>
    /// <para>
    /// Run mode: the realm's <c>carebridge-synthetic-data</c> client, tasks assigned to Cora. It waits in the dashboard
    /// unless <paramref name="startWithAppHost"/>; its <b>Reset demo data</b> command (and its Start button) runs it once,
    /// and it exits when the demo is populated.
    /// </para>
    /// <para>
    /// Publish mode: a Container Apps job with a manual trigger only (no schedule, no event), one replica, no retry: the
    /// generator's app registration in the external tenant (parameter <see cref="ClientIdParameterName"/>), its secret a
    /// Key Vault reference (<see cref="ClientSecretName"/>), and one <c>api://{tenant ID}/carebridge-{context}/.default</c>
    /// scope per API. Its managed identity signs in to PostgreSQL like the migrators.
    /// </para>
    /// </remarks>
    /// <param name="builder">The AppHost builder.</param>
    /// <param name="contexts">Every context, by name; the APIs it calls must be among them.</param>
    /// <param name="bffDatabase">The BFF's database.</param>
    /// <param name="identity">The identity provider of the mode.</param>
    /// <param name="keyVault">The environment's Key Vault, in publish mode.</param>
    /// <param name="startWithAppHost">Whether it runs as soon as the APIs are up, in run mode.</param>
    /// <returns>The generator.</returns>
    public static IResourceBuilder<DotnetProjectResource> AddDemoReset(
        this IDistributedApplicationBuilder builder,
        IReadOnlyDictionary<string, CareBridgeContextResources> contexts,
        IResourceBuilder<AzurePostgresFlexibleServerDatabaseResource> bffDatabase,
        ICareBridgeIdentityProvider identity,
        IResourceBuilder<AzureKeyVaultResource>? keyVault,
        bool startWithAppHost)
    {
        ArgumentNullException.ThrowIfNull(builder);
        ArgumentNullException.ThrowIfNull(contexts);
        ArgumentNullException.ThrowIfNull(bffDatabase);
        ArgumentNullException.ThrowIfNull(identity);

        // Launch profiles are not committed (.gitignore), so every setting comes from here and its appsettings.json.
        var generator = builder.AddDotnetProject(ResourceName, "../../../tools/SyntheticData/CareBridge.SyntheticData.csproj", options => options.ExcludeLaunchProfile = true);

        foreach (var name in ApiContexts)
        {
            var api = contexts[name].Api;
            generator.WithReference(api).WaitFor(api);
        }

        foreach (var context in contexts.Values)
        {
            generator.WithReference(context.Database).WithPostgresPoolCap(context.Database, MaxPoolSize);
        }

        generator.WithReference(bffDatabase).WithPostgresPoolCap(bffDatabase, MaxPoolSize);

        switch (identity)
        {
            case CareBridgeIdentityResources keycloak:
                foreach (var name in ApiContexts)
                {
                    contexts[name].TrustMachineClient(CareBridgeIdentityHostingExtensions.SyntheticDataClientId);
                }

                generator
                    .WithCareBridgeClientCredentials(keycloak, CareBridgeIdentityHostingExtensions.SyntheticDataClientId)
                    .WithEnvironment("SyntheticData__CoordinatorSubject", LocalCoordinatorSubject)
                    .WithCommand(
                        ResetCommandName,
                        "Reset demo data",
                        RunAsync,
                        new CommandOptions
                        {
                            Description = "Empties the demo data of every context and populates the synthetic demo dataset again (tools/SyntheticData).",
                            ConfirmationMessage = "Reset the demo? Every case, reading, alert, task, appointment, notification, audit record and insights figure is replaced with the synthetic demo dataset.",
                            IconName = "ArrowCounterclockwise",
                            IsHighlighted = true,
                            UpdateState = context => IsRunning(context.ResourceSnapshot.State?.Text)
                                ? ResourceCommandState.Disabled
                                : ResourceCommandState.Enabled,
                        });
                if (!startWithAppHost)
                {
                    generator.WithExplicitStart();
                }

                break;

            case CareBridgeEntraExternalIdResources entra:
                ArgumentNullException.ThrowIfNull(keyVault);
                var clientId = builder.AddParameter(ClientIdParameterName);
                foreach (var name in ApiContexts)
                {
                    // The generator is the only machine client in Azure (the device simulator is never published), so
                    // its app registration is the first entry of each API's list.
                    contexts[name].Api.WithEnvironment("CareBridge__Security__MachineClients__0", clientId);
                }

                generator
                    .WithEnvironment("CareBridge__ClientCredentials__Authority", entra.Authority)
                    .WithEnvironment("CareBridge__ClientCredentials__ClientId", clientId)
                    .WithEnvironment("CareBridge__ClientCredentials__ClientSecret", keyVault.GetSecret(ClientSecretName))
                    .WithEnvironment("SyntheticData__CareManagement__Scope", ReferenceExpression.Create($"api://{entra.TenantId}/carebridge-care-management/.default"))
                    .WithEnvironment("SyntheticData__Monitoring__Scope", ReferenceExpression.Create($"api://{entra.TenantId}/carebridge-monitoring/.default"))
                    .WithEnvironment("SyntheticData__Coordination__Scope", ReferenceExpression.Create($"api://{entra.TenantId}/carebridge-coordination/.default"))
                    .WithRoleAssignments(keyVault, KeyVaultBuiltInRole.KeyVaultSecretsUser)
                    .PublishAsAzureContainerAppJob((_, job) =>
                    {
                        job.Configuration.ReplicaTimeout = JobTimeoutSeconds;
                        job.Configuration.ReplicaRetryLimit = 0;
                        // Manual only: started with 'az containerapp job start', never on a schedule or an event.
                        job.Configuration.ManualTriggerConfig = new JobConfigurationManualTriggerConfig { Parallelism = 1, ReplicaCompletionCount = 1 };
                    });
                break;

            default:
                throw new ArgumentException($"Unknown identity provider {identity.GetType().Name}.", nameof(identity));
        }

        return generator;
    }

    private static bool IsRunning(string? state) =>
        state == KnownResourceStates.Running || state == KnownResourceStates.Starting || state == KnownResourceStates.Waiting
        || state == KnownResourceStates.Stopping || state == KnownResourceStates.Building;

    /// <summary>Runs the generator once: the Start command of its own resource, which also works after it exited.</summary>
    private static async Task<ExecuteCommandResult> RunAsync(ExecuteCommandContext context)
    {
        var commands = context.Services.GetRequiredService<ResourceCommandService>();
        var result = await commands.ExecuteCommandAsync(context.ResourceName, KnownResourceCommands.StartCommand, context.CancellationToken);
        return result.Success
            ? CommandResults.Success()
            : CommandResults.Failure(result.Message ?? "The demo reset did not start.");
    }
}
