using System.Text.RegularExpressions;
using Aspire.Hosting.Azure;
using Microsoft.Extensions.Logging.Abstractions;

namespace CareBridge.AppHost.Tests;

/// <summary>
/// Azure Monitor in the published environment (#96), checked without Azure: every container app exports to Application
/// Insights, the alerts go to an action group whose e-mail is a deployment parameter, the SLO burn-rate alerts and the
/// availability test exist, the dead-letter alerts (#278) watch every topic and every context's Wolverine table, and the
/// operations workbook queries exactly the metric instruments the services define.
/// </summary>
public sealed partial class AppHostAzureMonitorTests
{
    private static readonly string[] ContainerApps = ["bff", "care-management", "monitoring", "coordination", "notifications", "audit", "insights"];

    [Fact]
    public async Task PublishModel_EveryContainerApp_ExportsToApplicationInsights_AndNoMigrationJobDoes()
    {
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var appHost = await CreatePublishModelAsync(cancellationToken);

        foreach (var name in ContainerApps)
        {
            var environment = await GetEnvironmentAsync(Assert.Single(appHost.Resources, resource => resource.Name == name));
            Assert.True(environment.TryGetValue("APPLICATIONINSIGHTS_CONNECTION_STRING", out var connectionString), $"{name} has no Application Insights connection string.");
            Assert.Contains("appinsights", connectionString, StringComparison.Ordinal);
        }

        var migrator = await GetEnvironmentAsync(Assert.Single(appHost.Resources, resource => resource.Name == "bff-migrator"));
        Assert.DoesNotContain("APPLICATIONINSIGHTS_CONNECTION_STRING", migrator.Keys);
    }

    [Fact]
    public void Bicep_EveryContainerApp_GetsTheApplicationInsightsConnectionString()
    {
        foreach (var name in ContainerApps)
        {
            var app = ReadBicep(name, $"{name}.bicep");
            Assert.Contains("name: 'APPLICATIONINSIGHTS_CONNECTION_STRING'", app, StringComparison.Ordinal);
        }
    }

    [Fact]
    public void Bicep_AlertEmail_IsAnOptionalDeploymentParameter_AndNoAddressIsInlined()
    {
        var main = ReadBicep(".", "main.bicep");
        Assert.Contains("param alert_email string = 'none'", main, StringComparison.Ordinal);
        Assert.Contains("alertEmail: alert_email", main, StringComparison.Ordinal);

        var routing = ReadBicep("alert-routing", "alert-routing.bicep");
        Assert.Contains("'Microsoft.Insights/actionGroups@", routing, StringComparison.Ordinal);
        // A receiver only for an address: the default 'none' publishes an action group without one.
        Assert.Contains("!contains(alertEmail, '@')", routing, StringComparison.Ordinal);

        foreach (var file in Directory.GetFiles(InfraDirectory(), "*.bicep", SearchOption.AllDirectories))
        {
            Assert.DoesNotMatch(EmailAddressPattern(), File.ReadAllText(file));
        }
    }

    [Fact]
    public void Bicep_SloAlerts_ProbeTheBff_AndAlertOnBothSlos_InThreeBurnRateWindows()
    {
        var slo = ReadBicep("slo-alerts", "slo-alerts.bicep");

        // The standard availability test on the BFF's public readiness endpoint.
        Assert.Contains("'Microsoft.Insights/webtests@", slo, StringComparison.Ordinal);
        Assert.Contains("kind: 'standard'", slo, StringComparison.Ordinal);
        Assert.Contains("'https://bff.${containerAppsDefaultDomain}/health/ready'", slo, StringComparison.Ordinal);

        // The objectives of docs/architecture/05-quality-attributes.md.
        Assert.Contains("param availabilityTarget string = '0.995'", slo, StringComparison.Ordinal);
        Assert.Contains("param latencyTarget string = '0.95'", slo, StringComparison.Ordinal);
        Assert.Contains("param latencyThresholdMs string = '500'", slo, StringComparison.Ordinal);

        // The availability SLI counts the BFF's HTTP requests: its live relay's consumer spans (#301) are AppRequests rows
        // too, without a URL, and in the workbook's availability tile as well.
        Assert.Contains("where AppRoleName == \"bff\" and isnotempty(Url)", slo, StringComparison.Ordinal);
        Assert.Contains("AppRequests | where AppRoleName == \"bff\" and isnotempty(Url)", ReadBicep("workbook", "workbook.bicep"), StringComparison.Ordinal);

        // Multi-window, multi-burn-rate: 14.4x over 1 h and 5 min, 6x over 6 h and 30 min, 3x over 1 day and 2 h.
        Assert.Matches(BurnRateWindow("1h", "5m", "14.4"), slo);
        Assert.Matches(BurnRateWindow("6h", "30m", "6"), slo);
        Assert.Matches(BurnRateWindow("1d", "2h", "3"), slo);
        Assert.Contains("'Microsoft.Insights/scheduledQueryRules@", slo, StringComparison.Ordinal);
        Assert.Contains("actionGroupId", slo, StringComparison.Ordinal);

        var main = ReadBicep(".", "main.bicep");
        Assert.Contains("actionGroupId: alert_routing.outputs.id", main, StringComparison.Ordinal);
        Assert.Contains("containerAppsDefaultDomain: aca.outputs.AZURE_CONTAINER_APPS_ENVIRONMENT_DEFAULT_DOMAIN", main, StringComparison.Ordinal);
    }

    [Fact]
    public void Bicep_DeadLetterAlert_WatchesEveryTopicOfTheNamespace_AndRoutesToTheActionGroup()
    {
        var slo = ReadBicep("slo-alerts", "slo-alerts.bicep");

        // A metric alert on the namespace: the maximum of DeadletteredMessages over 15 minutes, one time series per topic.
        Assert.Contains("'Microsoft.Insights/metricAlerts@", slo, StringComparison.Ordinal);
        Assert.Contains("metricNamespace: 'Microsoft.ServiceBus/namespaces'", slo, StringComparison.Ordinal);
        Assert.Contains("metricName: 'DeadletteredMessages'", slo, StringComparison.Ordinal);
        Assert.Matches(DeadLetterDimension(), slo);
        Assert.Contains("timeAggregation: 'Maximum'", slo, StringComparison.Ordinal);
        Assert.Matches(DeadLetterSchedule(), slo);
        Assert.Contains("actionGroupId: actionGroupId", slo, StringComparison.Ordinal);
        Assert.Contains("docs/runbooks/dead-letter-replay.md", slo, StringComparison.Ordinal);
        Assert.True(File.Exists(Path.Combine(RepositoryRoot(), "docs", "runbooks", "dead-letter-replay.md")));

        // The namespace comes from the messaging module's output: no new deployment input.
        var main = ReadBicep(".", "main.bicep");
        Assert.Contains("serviceBusNamespaceId: messaging.outputs.id", main, StringComparison.Ordinal);
    }

    [Fact]
    public void Bicep_WolverineDeadLetterAlert_WatchesTheTableCountOfEveryContext_AndRoutesToTheActionGroup()
    {
        var slo = ReadBicep("slo-alerts", "slo-alerts.bicep");

        // A log alert on the workspace, evaluated every 15 minutes over the last 15 minutes, severity 3.
        Assert.Matches(WolverineDeadLetterSchedule(), slo);

        // The query reads the dead-letter gauge the code defines (MessagingTelemetry), for the Wolverine table only, latest
        // value per context.
        Assert.Contains("Name == \"carebridge.messaging.dead_letters\"", slo, StringComparison.Ordinal);
        Assert.Contains("tostring(Properties[\"carebridge.dead_letter.store\"]) == \"wolverine\"", slo, StringComparison.Ordinal);
        var literals = StringLiteralsInCode();
        Assert.Contains("carebridge.messaging.dead_letters", literals);
        Assert.Contains("carebridge.dead_letter.store", literals);
        Assert.Contains(
            SourceFiles().Select(File.ReadAllText),
            source => source.Contains("public const string WolverineStore = \"wolverine\";", StringComparison.Ordinal));
        Assert.Contains("summarize arg_max(TimeGenerated, Sum) by AppRoleName", slo, StringComparison.Ordinal);
        Assert.Contains("| where Sum > 0", slo, StringComparison.Ordinal);
        Assert.Contains("query: trim(wolverineDeadLettersQuery)", slo, StringComparison.Ordinal);
        Assert.Contains("A context reports dead letters in its wolverine_dead_letters table", slo, StringComparison.Ordinal);
    }

    [Fact]
    public void Bicep_Workbook_QueriesEveryCareBridgeInstrument_AndNoOther()
    {
        var workbook = ReadBicep("workbook", "workbook.bicep");
        var queried = WorkbookMetricName().Matches(workbook).Select(match => match.Groups["name"].Value).ToHashSet(StringComparer.Ordinal);
        var defined = InstrumentsDefinedInCode();

        Assert.NotEmpty(defined);
        // Every instrument the services define has a panel...
        Assert.Empty(defined.Except(queried, StringComparer.Ordinal).Order(StringComparer.Ordinal));
        // ...and every carebridge.* name the workbook queries is an instrument or a tag key the code uses.
        var literals = StringLiteralsInCode();
        Assert.Empty(queried.Where(name => !literals.Contains(name)).Order(StringComparer.Ordinal));
    }

    /// <summary>
    /// The names of the instruments the services create (CreateCareBridgeCounter, CreateCounter, CreateObservableGauge,
    /// CreateHistogram, CreateUpDownCounter), with constants resolved, that start with <c>carebridge.</c>.
    /// </summary>
    private static HashSet<string> InstrumentsDefinedInCode()
    {
        var sources = SourceFiles().Select(File.ReadAllText).ToList();
        var constants = sources.SelectMany(source => ConstantPattern().Matches(source))
            .GroupBy(match => match.Groups["name"].Value, StringComparer.Ordinal)
            .ToDictionary(group => group.Key, group => group.Select(match => match.Groups["value"].Value).ToList(), StringComparer.Ordinal);

        var instruments = new HashSet<string>(StringComparer.Ordinal);
        foreach (Match match in sources.SelectMany(source => InstrumentCreationPattern().Matches(source)))
        {
            var argument = match.Groups["argument"].Value;
            if (argument.StartsWith('"'))
            {
                instruments.Add(argument.Trim('"'));
            }
            else if (constants.TryGetValue(argument.Split('.')[^1], out var values))
            {
                instruments.UnionWith(values);
            }
        }

        return instruments.Where(name => name.StartsWith("carebridge.", StringComparison.Ordinal)).ToHashSet(StringComparer.Ordinal);
    }

    private static HashSet<string> StringLiteralsInCode() =>
        SourceFiles().SelectMany(file => StringLiteralPattern().Matches(File.ReadAllText(file)))
            .Select(match => match.Groups["value"].Value)
            .ToHashSet(StringComparer.Ordinal);

    private static IEnumerable<string> SourceFiles() =>
        Directory.GetFiles(Path.Combine(RepositoryRoot(), "src"), "*.cs", SearchOption.AllDirectories)
            .Where(file => !file.Contains($"{Path.DirectorySeparatorChar}obj{Path.DirectorySeparatorChar}", StringComparison.Ordinal)
                && !file.Contains($"{Path.DirectorySeparatorChar}bin{Path.DirectorySeparatorChar}", StringComparison.Ordinal));

    private static Regex BurnRateWindow(string longWindow, string shortWindow, string burnRate) => new(
        $@"longWindow: '{Regex.Escape(longWindow)}'\s+shortWindow: '{Regex.Escape(shortWindow)}'\s+burnRate: '{Regex.Escape(burnRate)}'",
        RegexOptions.None,
        TimeSpan.FromSeconds(1));

    // A carebridge.* name in double quotes, as the workbook's KQL writes metric names and tag keys.
    [GeneratedRegex(@"[""'](?<name>carebridge\.[a-z0-9_.]+)[""']")]
    private static partial Regex WorkbookMetricName();

    [GeneratedRegex(@"const string (?<name>\w+) = ""(?<value>[^""]+)"";")]
    private static partial Regex ConstantPattern();

    [GeneratedRegex(@"\.(?:CreateCareBridgeCounter|CreateCounter<\w+>|CreateObservableGauge(?:<\w+>)?|CreateHistogram<\w+>|CreateUpDownCounter<\w+>)\(\s*(?<argument>""[^""]+""|[A-Za-z_][\w.]*)")]
    private static partial Regex InstrumentCreationPattern();

    [GeneratedRegex(@"""(?<value>carebridge\.[a-z0-9_.]+)""")]
    private static partial Regex StringLiteralPattern();

    [GeneratedRegex(@"name: 'EntityName'\s+operator: 'Include'\s+values: \[\s+'\*'\s+\]")]
    private static partial Regex DeadLetterDimension();

    // Severity 3, evaluated every 15 minutes over the last 15 minutes, firing above 0.
    [GeneratedRegex(@"name: '\$\{namePrefix\}-servicebus-dead-letters'[\s\S]+?severity: 3[\s\S]+?evaluationFrequency: 'PT15M'\s+windowSize: 'PT15M'[\s\S]+?operator: 'GreaterThan'\s+threshold: 0")]
    private static partial Regex DeadLetterSchedule();

    // The workspace log alert: severity 3, every 15 minutes over 15 minutes, one result row or more, to the action group,
    // resolving by itself, with the runbook in its description.
    [GeneratedRegex(@"resource wolverineDeadLetterAlert 'Microsoft\.Insights/scheduledQueryRules@2023-12-01' = \{\s+name: '\$\{namePrefix\}-wolverine-dead-letters'[\s\S]+?docs/runbooks/dead-letter-replay\.md[\s\S]+?severity: 3[\s\S]+?scopes: \[\s+workspaceId\s+\]\s+evaluationFrequency: 'PT15M'\s+windowSize: 'PT15M'[\s\S]+?timeAggregation: 'Count'\s+operator: 'GreaterThan'\s+threshold: 0[\s\S]+?autoMitigate: true\s+actions: \{\s+actionGroups: \[\s+actionGroupId\s+\]")]
    private static partial Regex WolverineDeadLetterSchedule();

    [GeneratedRegex(@"[A-Za-z0-9._%+-]+@[A-Za-z0-9-]+\.[A-Za-z]{2,}")]
    private static partial Regex EmailAddressPattern();

    private static string ReadBicep(string module, string file) => File.ReadAllText(Path.Combine(InfraDirectory(), module, file));

    private static string InfraDirectory() => Path.Combine(RepositoryRoot(), "infra", "azure");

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

    private static Task<IDistributedApplicationTestingBuilder> CreatePublishModelAsync(CancellationToken cancellationToken) =>
        DistributedApplicationTestingBuilder.CreateAsync<Projects.CareBridge_AppHost>(
            ["--operation", "publish", "--publisher", "default", "--environment", "dev", "--output-path", Path.GetTempPath()],
            cancellationToken);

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
