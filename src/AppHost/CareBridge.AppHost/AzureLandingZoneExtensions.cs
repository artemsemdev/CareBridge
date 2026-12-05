using System.Globalization;
using System.Text.Json;
using Aspire.Hosting.Azure;
using Aspire.Hosting.Azure.AppContainers;
using Azure.Provisioning;
using Azure.Provisioning.AppContainers;
using Azure.Provisioning.Expressions;
using Azure.Provisioning.KeyVault;
using Azure.Provisioning.OperationalInsights;
using Azure.Provisioning.PostgreSql;
using CareBridge.Hosting;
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

    /// <summary>
    /// The Aspire parameter with the e-mail address that receives the environment's alerts (#96): the action group of
    /// azure/alert-routing.bicep. Optional: its default, <see cref="NoAlertEmail"/>, leaves the action group without a
    /// receiver.
    /// </summary>
    public const string AlertEmailParameterName = "alert-email";

    /// <summary>
    /// The default of <see cref="AlertEmailParameterName"/>: no e-mail receiver. Aspire publishes no parameter with an empty
    /// value, so "none" stands for it; the module adds a receiver only for a value with an <c>@</c>.
    /// </summary>
    public const string NoAlertEmail = "none";

    /// <summary>The resource name of the module with the action group (azure/alert-routing.bicep).</summary>
    public const string AlertRoutingResourceName = "alert-routing";

    /// <summary>The resource name of the module with the availability test and the SLO burn-rate alerts.</summary>
    public const string SloAlertsResourceName = "slo-alerts";

    /// <summary>The resource name of the module with the operations workbook (azure/workbook.bicep).</summary>
    public const string WorkbookResourceName = "workbook";

    /// <summary>
    /// The Aspire parameter that turns on the PostgreSQL stop schedule (#97): <c>true</c> or <c>false</c>, the default.
    /// </summary>
    public const string PostgresAutoStopParameterName = "postgres-auto-stop";

    /// <summary>The resource name of the module with the PostgreSQL stop schedule (azure/postgres-schedule.bicep).</summary>
    public const string PostgresScheduleResourceName = "postgres-schedule";

    /// <summary>
    /// Concurrent HTTP requests per replica at which a context API adds a replica; with none, it scales to zero after the
    /// platform's cool-down period (300 seconds).
    /// </summary>
    public const string HttpConcurrentRequests = "10";

    /// <summary>The resource name of the workspace-based Application Insights component.</summary>
    public const string ApplicationInsightsResourceName = "appinsights";

    /// <summary>
    /// The default monthly budget of an environment, in US dollars (ADR-017, "Cost guardrails"): above the <c>dev</c> typical
    /// case with PostgreSQL B2s always on, below its upper bound (raised from 50 with the B2s server, #272).
    /// </summary>
    public const string DefaultMonthlyBudgetUsd = "100";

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
        var appInsights = builder.AddAzureApplicationInsights(ApplicationInsightsResourceName, logs);

        // Compute: Consumption-only Container Apps environment. It brings the Basic container registry and the
        // user-assigned identity that pulls images; every app and job deployed later gets its own identity.
        var containerApps = builder.AddAzureContainerAppEnvironment("aca")
            .WithAzureLogAnalyticsWorkspace(logs);

        // The Key Vault (AddCareBridgeKeyVault) is added by the AppHost before the BFF, which references it.

        // PostgreSQL Flexible Server, Burstable B2s, PostgreSQL 18, 32 GiB, Microsoft Entra authentication only: there is
        // no password, and every app and migrator signs in with its own managed identity (#60). The operators' group in
        // the workforce tenant is an Entra administrator as well, so people sign in with their own accounts
        // (docs/deployment/azure.md, "Database access").
        var adminGroupObjectId = builder.AddParameter(PostgresAdminGroupObjectIdParameterName);
        var adminGroupName = builder.AddParameter(PostgresAdminGroupNameParameterName);
        postgres.ConfigureInfrastructure(infrastructure =>
        {
            var server = infrastructure.GetProvisionableResources().OfType<PostgreSqlFlexibleServer>().Single();
            // B2s, not B1ms: B1ms allows 35 user connections, fewer than the services' capped pools need; B2s allows 414
            // (CareBridgePostgresConnectionBudget, #272).
            server.Sku = new PostgreSqlFlexibleServerSku { Name = CareBridgePostgresConnectionBudget.ServerSkuName, Tier = PostgreSqlFlexibleServerSkuTier.Burstable };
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

        // Observability in Azure (#96): every app exports to Application Insights, alerts go to one action group, and the
        // SLOs, the availability test and the operations workbook read the workspace.
        AddAzureMonitorExport(builder, appInsights);
        var actionGroupId = AddAlertRouting(builder, options);
        AddServiceLevelObjectives(builder, options, logs, appInsights, containerApps, serviceBus, actionGroupId);
        AddWorkbook(builder, options, logs);

        // Cost guardrails (#97, ADR-017): the budget alerts through the same action group, the context APIs scale to zero,
        // and PostgreSQL can stop outside demo hours.
        AddBudget(builder, options, actionGroupId);
        ConfigureScaleToZero(builder, options);
        AddPostgresSchedule(builder, options, postgres);

        return builder;
    }

    /// <summary>
    /// Gives every container app (the BFF and the context APIs, the apps customized with <c>PublishAsAzureContainerApp</c>)
    /// the Application Insights connection string, <c>APPLICATIONINSIGHTS_CONNECTION_STRING</c>, which turns on the Azure
    /// Monitor exporter in ServiceDefaults (#96). The migration jobs run for seconds and are left out; their console logs
    /// reach the workspace through the Container Apps environment.
    /// </summary>
    private static void AddAzureMonitorExport(IDistributedApplicationBuilder builder, IResourceBuilder<AzureApplicationInsightsResource> appInsights)
    {
        var apps = builder.Resources.OfType<IResourceWithEnvironment>()
            .Where(project => project.HasAnnotationOfType<AzureContainerAppCustomizationAnnotation>())
            .ToList();
        foreach (var app in apps)
        {
            builder.CreateResourceBuilder(app).WithReference(appInsights);
        }
    }

    /// <summary>The action group that every alert of the environment notifies (azure/alert-routing.bicep, #96).</summary>
    private static BicepOutputReference AddAlertRouting(IDistributedApplicationBuilder builder, AzureLandingZoneOptions options)
    {
        // Optional and not a secret: the default publishes an action group without a receiver.
        var alertEmail = builder.AddParameter(AlertEmailParameterName, NoAlertEmail, publishValueAsDefault: true);

        var routing = builder.AddBicepTemplate(AlertRoutingResourceName, "azure/alert-routing.bicep")
            .WithParameter("namePrefix", options.ResourceNamePrefix)
            .WithParameter("alertEmail", alertEmail)
            .WithParameter("tagsJson", JsonSerializer.Serialize(options.Tags));
        return routing.GetOutput("id");
    }

    /// <summary>
    /// The SLOs (#96, docs/architecture/05-quality-attributes.md): the standard availability test on the BFF's public URL
    /// and the multi-window burn-rate alerts of the availability and latency objectives, and next to them the Service Bus
    /// dead-letter alert (#278) (azure/slo-alerts.bicep).
    /// </summary>
    private static void AddServiceLevelObjectives(
        IDistributedApplicationBuilder builder,
        AzureLandingZoneOptions options,
        IResourceBuilder<AzureLogAnalyticsWorkspaceResource> logs,
        IResourceBuilder<AzureApplicationInsightsResource> appInsights,
        IResourceBuilder<AzureContainerAppEnvironmentResource> containerApps,
        IResourceBuilder<AzureServiceBusResource> serviceBus,
        BicepOutputReference actionGroupId)
    {
        builder.AddBicepTemplate(SloAlertsResourceName, "azure/slo-alerts.bicep")
            .WithParameter("namePrefix", options.ResourceNamePrefix)
            .WithParameter("appInsightsId", new BicepOutputReference("id", appInsights.Resource))
            .WithParameter("workspaceId", new BicepOutputReference("logAnalyticsWorkspaceId", logs.Resource))
            .WithParameter("actionGroupId", actionGroupId)
            .WithParameter("containerAppsDefaultDomain", new BicepOutputReference("AZURE_CONTAINER_APPS_ENVIRONMENT_DEFAULT_DOMAIN", containerApps.Resource))
            .WithParameter("serviceBusNamespaceId", new BicepOutputReference("id", serviceBus.Resource))
            .WithDemoHours(options)
            .WithParameter("tagsJson", JsonSerializer.Serialize(options.Tags));
    }

    /// <summary>The operations workbook: RED metrics per service, the SLOs and the domain metrics (azure/workbook.bicep, #96).</summary>
    private static void AddWorkbook(IDistributedApplicationBuilder builder, AzureLandingZoneOptions options, IResourceBuilder<AzureLogAnalyticsWorkspaceResource> logs)
    {
        builder.AddBicepTemplate(WorkbookResourceName, "azure/workbook.bicep")
            .WithParameter("namePrefix", options.ResourceNamePrefix)
            .WithParameter("workspaceId", new BicepOutputReference("logAnalyticsWorkspaceId", logs.Resource))
            .WithDemoHours(options)
            .WithParameter("tagsJson", JsonSerializer.Serialize(options.Tags));
    }

    /// <summary>Passes the demo hours (AzureLandingZone:DemoHours*) to a module as strings, which Bicep converts.</summary>
    private static IResourceBuilder<AzureBicepResource> WithDemoHours(this IResourceBuilder<AzureBicepResource> module, AzureLandingZoneOptions options) =>
        module.WithParameter("demoHoursStartUtc", options.DemoHoursStartUtc.ToString(CultureInfo.InvariantCulture))
            .WithParameter("demoHoursEndUtc", options.DemoHoursEndUtc.ToString(CultureInfo.InvariantCulture))
            .WithParameter("demoWeekdaysOnly", options.DemoWeekdaysOnly ? "true" : "false");

    /// <summary>
    /// A monthly cost budget on the environment's resource group with alerts at 50, 80 and 100 % of actual spend and
    /// 100 % of forecast spend (ADR-017). They go to the action group, whose e-mail receiver is <c>alert-email</c>, and to
    /// the resource group's owners (#97). Budgets alert; they never stop resources.
    /// </summary>
    private static void AddBudget(IDistributedApplicationBuilder builder, AzureLandingZoneOptions options, BicepOutputReference actionGroupId)
    {
        var monthlyBudget = builder.AddParameter(BudgetParameterName, DefaultMonthlyBudgetUsd, publishValueAsDefault: true);

        builder.AddBicepTemplate("budget", "azure/budget.bicep")
            .WithParameter("budgetName", $"{AzureLandingZoneOptions.NamePrefix}-{options.Environment}-budget")
            .WithParameter("monthlyBudgetUsd", monthlyBudget)
            .WithParameter("actionGroupId", actionGroupId);
    }

    /// <summary>
    /// Scale to zero (#97, ADR-017 cost guardrail 2). Every context API gets <c>minReplicas: 0</c> and an HTTP scale rule,
    /// so it runs only while it receives requests, and at most <see cref="CareBridgePostgresConnectionBudget.ContextApiMaxReplicas"/>
    /// replicas, which the PostgreSQL connection budget counts (#272); with <c>AzureLandingZone:WarmContextsDuringDemoHours</c> a KEDA
    /// <c>cron</c> rule also holds one replica during demo hours, so integration events are consumed as they arrive.
    /// Service Bus scale rules are not used: KEDA's <c>azure-servicebus</c> scaler reads subscription lengths with Manage
    /// rights (Azure Service Bus Data Owner), which the apps' identities do not get (#60).
    /// <para>
    /// The BFF is the one app that keeps <c>minReplicas: 1</c> (and <c>maxReplicas: 1</c>, <c>WithLiveUpdates</c>): it is
    /// the public entry point, which the availability test (#96) calls every few minutes, so it would not stay at zero
    /// anyway; its SignalR connections and the Service Bus listener behind them need a running replica; and a replica at
    /// its minimum count that does nothing is billed at the idle rate.
    /// </para>
    /// </summary>
    private static void ConfigureScaleToZero(IDistributedApplicationBuilder builder, AzureLandingZoneOptions options)
    {
        // The apps already carry PublishAsAzureContainerApp customizations (PublishWithRevisionRollback); one more runs
        // after them. The annotation is added directly because PublishAsAzureContainerApp is typed per resource kind.
        var contextApis = builder.Resources
            .Where(app => app.HasAnnotationOfType<AzureContainerAppCustomizationAnnotation>()
                && !string.Equals(app.Name, CareBridgeBffHostingExtensions.BffResourceName, StringComparison.Ordinal))
            .ToList();
        foreach (var app in contextApis)
        {
            app.Annotations.Add(new AzureContainerAppCustomizationAnnotation((_, containerApp) => ScaleToZero(containerApp, options)));
        }
    }

    private static void ScaleToZero(ContainerApp app, AzureLandingZoneOptions options)
    {
        var scale = app.Template.Scale;
        scale.MinReplicas = 0;

        // Bounded, so that the replicas' connection pools fit the PostgreSQL server (#272). Container Apps' default is 10.
        scale.MaxReplicas = CareBridgePostgresConnectionBudget.ContextApiMaxReplicas;
        scale.Rules.Add(new ContainerAppScaleRule
        {
            Name = "http",
            Http = new ContainerAppHttpScaleRule { Metadata = { ["concurrentRequests"] = HttpConcurrentRequests } },
        });

        if (!options.WarmContextsDuringDemoHours)
        {
            return;
        }

        // KEDA's cron scaler: one replica from the start to the end of demo hours. Demo hours ending at 24 end at 00:00.
        var days = options.DemoWeekdaysOnly ? "1-5" : "*";
        scale.Rules.Add(new ContainerAppScaleRule
        {
            Name = "demo-hours",
            Custom = new ContainerAppCustomScaleRule
            {
                CustomScaleRuleType = "cron",
                Metadata =
                {
                    ["timezone"] = "Etc/UTC",
                    ["start"] = string.Create(CultureInfo.InvariantCulture, $"0 {options.DemoHoursStartUtc} * * {days}"),
                    ["end"] = string.Create(CultureInfo.InvariantCulture, $"0 {options.DemoHoursEndUtc % 24} * * {days}"),
                    ["desiredReplicas"] = "1",
                },
            },
        });
    }

    /// <summary>
    /// The PostgreSQL stop schedule (#97, ADR-017 cost guardrail 3, azure/postgres-schedule.bicep): Logic Apps that stop
    /// the server after demo hours and start it before them, deployed disabled unless <c>postgres-auto-stop</c> is
    /// <c>true</c>.
    /// </summary>
    private static void AddPostgresSchedule(
        IDistributedApplicationBuilder builder,
        AzureLandingZoneOptions options,
        IResourceBuilder<AzurePostgresFlexibleServerResource> postgres)
    {
        var autoStop = builder.AddParameter(PostgresAutoStopParameterName, "false", publishValueAsDefault: true);

        builder.AddBicepTemplate(PostgresScheduleResourceName, "azure/postgres-schedule.bicep")
            .WithParameter("namePrefix", options.ResourceNamePrefix)
            .WithParameter("postgresServerName", new BicepOutputReference("name", postgres.Resource))
            .WithParameter("autoStop", autoStop)
            .WithDemoHours(options)
            .WithParameter("tagsJson", JsonSerializer.Serialize(options.Tags));
    }
}
