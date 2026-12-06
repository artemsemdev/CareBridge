using System.Text.Json;
using System.Text.RegularExpressions;
using Aspire.Hosting.Azure;
using Aspire.Hosting.Kubernetes;

namespace CareBridge.AppHost.Tests;

/// <summary>
/// The Kubernetes target (#116, docs/deployment/kubernetes.md), checked without a cluster: the AppHost's publish model
/// with <c>AppHost:PublishTarget=Kubernetes</c>, and the Helm chart in deploy/kubernetes/chart that
/// <c>scripts/ci/verify-kubernetes-manifests.sh</c> keeps identical to what the AppHost generates. The chart holds
/// CareBridge's own workloads only, no credential, every migrator as a Helm hook Job, every app with probes and every
/// workload under the restricted security context.
/// </summary>
public sealed partial class AppHostKubernetesPublishTests
{
    private static readonly string[] Contexts = ["care-management", "monitoring", "coordination", "notifications", "audit", "insights"];

    [Fact]
    public async Task PublishModel_Kubernetes_HasTheWorkloadsOnly_AndNoAzureResource()
    {
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var appHost = await CreatePublishModelAsync(cancellationToken);

        Assert.True(appHost.ExecutionContext.IsPublishMode);
        Assert.Single(appHost.Resources.OfType<KubernetesEnvironmentResource>());
        // PostgreSQL, Service Bus, Keycloak and Mailpit are the cluster's: no Azure resource and no container of them.
        Assert.Empty(appHost.Resources.OfType<IAzureResource>());
        Assert.DoesNotContain(appHost.Resources, resource => resource is ContainerResource && resource.Name is "keycloak" or "mailpit" or "postgres");
        // No SPA dev server, no demo reset: the BFF's image serves the SPA build.
        Assert.DoesNotContain(appHost.Resources, resource => resource.Name is "web" or "demo-reset");

        var computeResources = appHost.Resources.OfType<IComputeResource>().Select(resource => resource.Name).Order(StringComparer.Ordinal).ToList();
        string[] expected = ["bff", "bff-migrator", .. Contexts, .. Contexts.Select(context => $"{context}-migrator")];
        Assert.Equal(expected.Order(StringComparer.Ordinal), computeResources);
    }

    [Fact]
    public void Chart_Values_HoldNoSecret()
    {
        var values = File.ReadAllText(Path.Combine(ChartDirectory(), "values.yaml"));

        // Every value under secrets: is empty; the deployment sets them (scripts/ci/kind-deploy.sh generates them).
        var secrets = values[values.IndexOf("\nsecrets:\n", StringComparison.Ordinal)..values.IndexOf("\nconfig:\n", StringComparison.Ordinal)];
        foreach (Match value in LeafValuePattern().Matches(secrets))
        {
            Assert.True(value.Groups["value"].Value == "\"\"", $"secrets value '{value.Groups["key"].Value}' is not empty: {value.Value}");
        }

        foreach (var file in Directory.GetFiles(ChartDirectory(), "*", SearchOption.AllDirectories))
        {
            Assert.DoesNotMatch(CredentialPattern(), File.ReadAllText(file));
        }
    }

    [Fact]
    public void Chart_Migrators_AreHelmHookJobs_ThatRunOnce()
    {
        foreach (var migrator in Contexts.Prepend("bff").Select(name => $"{name}-migrator"))
        {
            var directory = Path.Combine(ChartDirectory(), "templates", migrator);
            Assert.False(File.Exists(Path.Combine(directory, "deployment.yaml")), $"{migrator} is a Deployment.");

            var job = File.ReadAllText(Path.Combine(directory, "job.yaml"));
            Assert.Contains("kind: \"Job\"", job, StringComparison.Ordinal);
            Assert.Contains($"name: \"{migrator}-job\"", job, StringComparison.Ordinal);
            Assert.Contains("helm.sh/hook: \"pre-install,pre-upgrade\"", job, StringComparison.Ordinal);
            Assert.Contains("helm.sh/hook-weight: \"0\"", job, StringComparison.Ordinal);
            Assert.Contains("backoffLimit: 0", job, StringComparison.Ordinal);
            Assert.Contains("restartPolicy: \"Never\"", job, StringComparison.Ordinal);

            // Its configuration and secrets exist before it: hooks with a lower weight.
            foreach (var file in new[] { "config.yaml", "secrets.yaml" })
            {
                var text = File.ReadAllText(Path.Combine(directory, file));
                Assert.Contains("helm.sh/hook-weight: \"-10\"", text, StringComparison.Ordinal);
            }
        }
    }

    [Fact]
    public void Chart_Apps_HaveStartupReadinessAndLivenessProbes()
    {
        foreach (var app in Contexts.Prepend("bff"))
        {
            var deployment = File.ReadAllText(Path.Combine(ChartDirectory(), "templates", app, "deployment.yaml"));
            Assert.Contains("startupProbe:", deployment, StringComparison.Ordinal);
            Assert.Contains("readinessProbe:", deployment, StringComparison.Ordinal);
            Assert.Contains("path: \"/health/ready\"", deployment, StringComparison.Ordinal);
            Assert.Contains("livenessProbe:", deployment, StringComparison.Ordinal);
            Assert.Contains("path: \"/health/live\"", deployment, StringComparison.Ordinal);
        }
    }

    [Fact]
    public void Chart_Workloads_RunUnderTheRestrictedSecurityContext()
    {
        var workloads = Directory.GetFiles(Path.Combine(ChartDirectory(), "templates"), "*.yaml", SearchOption.AllDirectories)
            .Where(file => Path.GetFileName(file) is "deployment.yaml" or "job.yaml")
            .ToList();

        // The apps, the migrators and the Aspire dashboard.
        Assert.Equal((Contexts.Length + 1) * 2 + 1, workloads.Count);
        foreach (var file in workloads)
        {
            var workload = File.ReadAllText(file);
            var name = Path.GetRelativePath(ChartDirectory(), file);

            // The pod's and the container's.
            Assert.True(RunAsNonRootPattern().Count(workload) == 2, $"{name} does not set runAsNonRoot on its pod and its container.");
            Assert.True(SeccompPattern().Count(workload) == 2, $"{name} does not set the RuntimeDefault seccomp profile on its pod and its container.");
            Assert.Contains("allowPrivilegeEscalation: false", workload, StringComparison.Ordinal);
            Assert.Contains("readOnlyRootFilesystem: true", workload, StringComparison.Ordinal);
            Assert.Contains("drop:\n                - \"ALL\"", workload, StringComparison.Ordinal);
            Assert.DoesNotContain("add:", workload, StringComparison.Ordinal);
            Assert.Contains("automountServiceAccountToken: false", workload, StringComparison.Ordinal);

            // The only writable directory: an emptyDir on /tmp.
            Assert.Contains("mountPath: \"/tmp\"", workload, StringComparison.Ordinal);
            Assert.Contains("- name: \"tmp\"\n          emptyDir: {}", workload, StringComparison.Ordinal);
        }
    }

    [Fact]
    public void Chart_ServiceBusEmulatorConfig_HasEveryConsumersSubscription()
    {
        using var config = JsonDocument.Parse(File.ReadAllText(Path.Combine(ChartDirectory(), "servicebus-emulator-config.json")));
        var topics = config.RootElement.GetProperty("UserConfig").GetProperty("Namespaces")[0].GetProperty("Topics").EnumerateArray().ToList();

        Assert.NotEmpty(topics);
        foreach (var topic in topics)
        {
            Assert.StartsWith("carebridge.", topic.GetProperty("Name").GetString(), StringComparison.Ordinal);
            Assert.NotEmpty(topic.GetProperty("Subscriptions").EnumerateArray());
        }
    }

    [GeneratedRegex(@"^ {4}(?<key>[^:\s]+): (?<value>.*)$", RegexOptions.Multiline)]
    private static partial Regex LeafValuePattern();

    // A password or key written into the chart: a connection string's Password= followed by anything but a template.
    [GeneratedRegex(@"Password=(?!\{\{)|SharedAccessKey=|AccountKey=", RegexOptions.IgnoreCase)]
    private static partial Regex CredentialPattern();

    [GeneratedRegex(@"^\s+runAsNonRoot: true$", RegexOptions.Multiline)]
    private static partial Regex RunAsNonRootPattern();

    [GeneratedRegex(@"^\s+seccompProfile:\n\s+type: ""RuntimeDefault""$", RegexOptions.Multiline)]
    private static partial Regex SeccompPattern();

    private static Task<IDistributedApplicationTestingBuilder> CreatePublishModelAsync(CancellationToken cancellationToken) =>
        DistributedApplicationTestingBuilder.CreateAsync<Projects.CareBridge_AppHost>(
            ["--operation", "publish", "--publisher", "default", "--output-path", Path.GetTempPath(), "--AppHost:PublishTarget", "Kubernetes"],
            cancellationToken);

    private static string ChartDirectory()
    {
        var directory = new DirectoryInfo(AppContext.BaseDirectory);
        while (directory is not null && !File.Exists(Path.Combine(directory.FullName, "CareBridge.slnx")))
        {
            directory = directory.Parent;
        }

        Assert.NotNull(directory);
        return Path.Combine(directory.FullName, "deploy", "kubernetes", "chart");
    }
}
