using Aspire.Hosting.Azure;
using Azure.Provisioning;
using Azure.Provisioning.Expressions;
using Azure.Provisioning.KeyVault;
using Azure.Provisioning.OperationalInsights;
using Azure.Provisioning.PostgreSql;
using Microsoft.Extensions.DependencyInjection;

namespace CareBridge.AppHost;

/// <summary>
/// The Azure landing zone of one environment (#57, ADR-017): Container Apps environment with its registry, Log
/// Analytics and Application Insights, Key Vault, the PostgreSQL Flexible Server and Service Bus namespace already in
/// the model, and a monthly budget. It exists only when the AppHost is published (<c>aspire publish</c>,
/// <c>aspire deploy</c>); in run mode these methods change nothing, so <c>aspire run</c> keeps its containers and the
/// Service Bus emulator and never contacts Azure. See docs/deployment/azure.md.
/// </summary>
internal static class AzureLandingZoneExtensions
{
    /// <summary>The Aspire parameter with the monthly budget in whole US dollars.</summary>
    public const string BudgetParameterName = "budget-monthly-usd";

    /// <summary>The Aspire parameter with the e-mail address that receives the budget alerts.</summary>
    public const string BudgetEmailParameterName = "budget-alert-email";

    /// <summary>The default monthly budget of an environment, in US dollars (ADR-017, "Cost guardrails").</summary>
    public const string DefaultMonthlyBudgetUsd = "50";

    /// <summary>
    /// The Aspire parameter with the object ID of the operators' Microsoft Entra group (workforce tenant) that becomes a
    /// PostgreSQL Entra administrator (#60). Not a secret.
    /// </summary>
    public const string PostgresAdminGroupObjectIdParameterName = "postgres-admin-group-object-id";

    /// <summary>The Aspire parameter with the display name of that group: the PostgreSQL role its members sign in as.</summary>
    public const string PostgresAdminGroupNameParameterName = "postgres-admin-group-name";

    /// <summary>The resource name of the environment's Key Vault.</summary>
    public const string KeyVaultResourceName = "keyvault";

    /// <summary>The resource name of the module with the Key Vault key that wraps the BFF's Data Protection keys.</summary>
    public const string BffDataProtectionKeyResourceName = "bff-dataprotection-key";

    /// <summary>
    /// The environment's Key Vault (publish mode only), for what a managed identity cannot replace (ADR-018, #60): the
    /// BFF's client secret in the external tenant, the demo personas' passwords and the key that wraps the BFF's Data
    /// Protection keys. RBAC mode; 7-day soft delete so a torn-down vault can be purged and its name reused quickly.
    /// Purge protection stays off for the same reason (dev and demo only).
    /// </summary>
    /// <param name="builder">The AppHost builder.</param>
    /// <returns>The Key Vault.</returns>
    public static IResourceBuilder<AzureKeyVaultResource> AddCareBridgeKeyVault(this IDistributedApplicationBuilder builder)
    {
        if (!builder.ExecutionContext.IsPublishMode)
        {
            throw new InvalidOperationException("The Azure Key Vault exists only when the AppHost is published.");
        }

        return builder.AddAzureKeyVault(KeyVaultResourceName)
            .ConfigureInfrastructure(infrastructure =>
            {
                var vault = infrastructure.GetProvisionableResources().OfType<KeyVaultService>().Single();
                vault.Properties.SoftDeleteRetentionInDays = 7;
            });
    }

    /// <summary>The Key Vault key that wraps the BFF's Data Protection key ring (azure/bff-dataprotection-key.bicep, #60).</summary>
    /// <param name="builder">The AppHost builder.</param>
    /// <param name="keyVault">The environment's Key Vault.</param>
    /// <returns>The versionless key identifier.</returns>
    public static BicepOutputReference AddBffDataProtectionKey(this IDistributedApplicationBuilder builder, IResourceBuilder<AzureKeyVaultResource> keyVault)
    {
        var key = builder.AddBicepTemplate(BffDataProtectionKeyResourceName, "azure/bff-dataprotection-key.bicep")
            .WithParameter("keyVaultName", keyVault.Resource.NameOutputReference);
        return key.GetOutput("keyUri");
    }

    /// <summary>
    /// Keeps local-only resources out of the Azure deployment: they still run with <c>aspire run</c>, but
    /// <c>aspire publish</c> and <c>aspire deploy</c> skip them.
    /// </summary>
    /// <param name="builder">The AppHost builder.</param>
    /// <param name="isLocalOnly">Selects the local-only resources.</param>
    /// <returns>The builder.</returns>
    public static IDistributedApplicationBuilder ExcludeFromAzure(this IDistributedApplicationBuilder builder, Func<IResource, bool> isLocalOnly)
    {
        if (!builder.ExecutionContext.IsPublishMode)
        {
            return builder;
        }

        foreach (var resource in builder.Resources.Where(isLocalOnly).ToList())
        {
            builder.CreateResourceBuilder(resource).ExcludeFromManifest();
        }

        return builder;
    }

    /// <summary>Adds the Azure landing zone resources and customizations, in publish mode only.</summary>
    /// <param name="builder">The AppHost builder.</param>
    /// <param name="postgres">The shared PostgreSQL server (a container in run mode).</param>
    /// <param name="serviceBus">The Service Bus namespace (the emulator in run mode).</param>
    /// <returns>The builder.</returns>
    public static IDistributedApplicationBuilder AddCareBridgeAzureLandingZone(
        this IDistributedApplicationBuilder builder,
        IResourceBuilder<AzurePostgresFlexibleServerResource> postgres,
        IResourceBuilder<AzureServiceBusResource> serviceBus)
    {
        if (!builder.ExecutionContext.IsPublishMode)
        {
            return builder;
        }

        var options = AzureLandingZoneOptions.From(builder.Configuration, builder.Environment.EnvironmentName);

        // One resource group per environment. Azure:ResourceGroup and Azure:Location can still be overridden through
        // configuration (Azure__ResourceGroup, Azure__Location); the subscription always comes from Azure__SubscriptionId.
        builder.Configuration["Azure:ResourceGroup"] ??= options.ResourceGroup;
        builder.Configuration["Azure:Location"] ??= "eastus";

        builder.Services.Configure<AzureProvisioningOptions>(provisioning =>
            provisioning.ProvisioningBuildOptions.InfrastructureResolvers.Insert(0, new AzureNamingConvention(options)));

        // Monitoring: one workspace for the Container Apps logs and the workspace-based Application Insights.
        var logs = builder.AddAzureLogAnalyticsWorkspace("logs")
            .ConfigureInfrastructure(infrastructure =>
            {
                var workspace = infrastructure.GetProvisionableResources().OfType<OperationalInsightsWorkspace>().Single();
                workspace.RetentionInDays = 30;
                workspace.WorkspaceCapping = new OperationalInsightsWorkspaceCapping { DailyQuotaInGB = options.LogDailyCapGb };
            });
        builder.AddAzureApplicationInsights("appinsights", logs);

        // Compute: Consumption-only Container Apps environment. It brings the Basic container registry and the
        // user-assigned identity that pulls images; every app and job deployed later gets its own identity.
        builder.AddAzureContainerAppEnvironment("aca")
            .WithAzureLogAnalyticsWorkspace(logs);

        // The Key Vault (AddCareBridgeKeyVault) is added by the AppHost before the BFF, which references it.

        // PostgreSQL Flexible Server, Burstable B1ms, PostgreSQL 18, 32 GiB, Microsoft Entra authentication only: there is
        // no password, and every app and migrator signs in with its own managed identity (#60). The operators' group in
        // the workforce tenant is an Entra administrator as well, so people sign in with their own accounts
        // (docs/deployment/azure.md, "Database access").
        var adminGroupObjectId = builder.AddParameter(PostgresAdminGroupObjectIdParameterName);
        var adminGroupName = builder.AddParameter(PostgresAdminGroupNameParameterName);
        postgres.ConfigureInfrastructure(infrastructure =>
        {
            var server = infrastructure.GetProvisionableResources().OfType<PostgreSqlFlexibleServer>().Single();
            server.Sku = new PostgreSqlFlexibleServerSku { Name = "Standard_B1ms", Tier = PostgreSqlFlexibleServerSkuTier.Burstable };
            // Azure.Provisioning predates PostgreSQL 18, so the version is a literal (Aspire writes "16" the same way).
            server.Version = new StringLiteralExpression("18");
            server.StorageSizeInGB = 32;

            infrastructure.Add(new PostgreSqlFlexibleServerActiveDirectoryAdministrator("operatorsAdmin")
            {
                Parent = server,
                Name = adminGroupObjectId.AsProvisioningParameter(infrastructure, "operatorsGroupObjectId"),
                PrincipalName = adminGroupName.AsProvisioningParameter(infrastructure, "operatorsGroupName"),
                PrincipalType = PostgreSqlFlexibleServerPrincipalType.Group,
                TenantId = BicepFunction.GetSubscription().TenantId,
            });
        });

        // Service Bus Standard: topics and subscriptions (Basic has queues only), local (SAS) authentication disabled by
        // Aspire. The module takes the SKU from its 'sku' parameter; its default is pinned here so that a change of
        // Aspire's default cannot change the tier. The topology declared on the resource with
        // AddCareBridgeIntegrationEvent is emitted as Bicep, the same declaration that feeds the emulator.
        serviceBus.ConfigureInfrastructure(infrastructure =>
        {
            var sku = infrastructure.GetProvisionableResources().OfType<ProvisioningParameter>().Single(parameter => parameter.BicepIdentifier == "sku");
            sku.Value = "Standard";
        });

        AddBudget(builder, options);

        return builder;
    }

    /// <summary>
    /// A monthly cost budget on the environment's resource group with alerts at 50, 80 and 100 % of actual spend and
    /// 100 % of forecast spend (ADR-017). Budgets alert; they never stop resources.
    /// </summary>
    private static void AddBudget(IDistributedApplicationBuilder builder, AzureLandingZoneOptions options)
    {
        var monthlyBudget = builder.AddParameter(BudgetParameterName, DefaultMonthlyBudgetUsd, publishValueAsDefault: true);
        var alertEmail = builder.AddParameter(BudgetEmailParameterName);

        builder.AddBicepTemplate("budget", "azure/budget.bicep")
            .WithParameter("budgetName", $"{AzureLandingZoneOptions.NamePrefix}-{options.Environment}-budget")
            .WithParameter("monthlyBudgetUsd", monthlyBudget)
            .WithParameter("alertEmail", alertEmail);
    }
}
