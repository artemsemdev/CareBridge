using Aspire.Hosting;
using Aspire.Hosting.ApplicationModel;
using Aspire.Hosting.Kubernetes;
using Aspire.Hosting.Kubernetes.Resources;
using YamlDotNet.Serialization;

namespace CareBridge.Hosting;

/// <summary>
/// AppHost helpers for the Kubernetes target (#116, docs/deployment/kubernetes.md): <c>aspire publish</c> with
/// <c>AppHost:PublishTarget=Kubernetes</c> writes a Helm chart (deploy/kubernetes) instead of the Azure Bicep. The chart
/// holds CareBridge's own workloads, the context APIs, the BFF and their migrators; PostgreSQL, the identity provider, the
/// Service Bus namespace and the SMTP server are dependencies the cluster provides, which the chart reaches through its
/// values.
/// </summary>
public static class CareBridgeKubernetesHostingExtensions
{
    /// <summary>The parameter with the PostgreSQL server's host name.</summary>
    public const string PostgresHostParameterName = "postgres-host";

    /// <summary>The parameter with the PostgreSQL login of the migrators and services.</summary>
    public const string PostgresUserNameParameterName = "postgres-username";

    /// <summary>The secret parameter with its password.</summary>
    public const string PostgresPasswordParameterName = "postgres-password";

    /// <summary>
    /// The parameter with the OIDC authority the BFF and the context APIs use, for example
    /// <c>http://keycloak:8080/realms/carebridge</c> inside the cluster.
    /// </summary>
    public const string IdentityAuthorityParameterName = "keycloak-authority";

    /// <summary>The Helm hook weight of the migrators' configuration and secrets: created before their Jobs.</summary>
    public const string MigratorConfigurationHookWeight = "-10";

    /// <summary>
    /// Gets a value indicating whether the AppHost is being published to Kubernetes: publish mode with a Kubernetes
    /// environment in the model (<c>AddKubernetesEnvironment</c>, added first by the AppHost when
    /// <c>AppHost:PublishTarget</c> is <c>Kubernetes</c>). The helpers of this library add the Kubernetes specifics then,
    /// and the Azure ones otherwise.
    /// </summary>
    /// <param name="builder">The AppHost builder.</param>
    /// <returns><see langword="true"/> when publishing to Kubernetes.</returns>
    public static bool IsKubernetesTarget(this IDistributedApplicationBuilder builder)
    {
        ArgumentNullException.ThrowIfNull(builder);
        return builder.ExecutionContext.IsPublishMode && builder.Resources.OfType<KubernetesEnvironmentResource>().Any();
    }

    /// <summary>
    /// Adds the PostgreSQL server of the Kubernetes target: a server outside the chart, reached with the parameters
    /// <see cref="PostgresHostParameterName"/>, <see cref="PostgresUserNameParameterName"/> and the secret
    /// <see cref="PostgresPasswordParameterName"/>, values of the chart.
    /// </summary>
    /// <param name="builder">The AppHost builder.</param>
    /// <returns>The server.</returns>
    public static CareBridgeExternalPostgres AddCareBridgeExternalPostgres(this IDistributedApplicationBuilder builder)
    {
        ArgumentNullException.ThrowIfNull(builder);

        return new CareBridgeExternalPostgres(
            builder.AddParameter(PostgresHostParameterName),
            builder.AddParameter(PostgresUserNameParameterName),
            builder.AddParameter(PostgresPasswordParameterName, secret: true));
    }

    /// <summary>
    /// Publishes a run-to-completion app, a migrator, as a Kubernetes <c>Job</c> instead of a <c>Deployment</c>, which
    /// would restart it every time it exits. The Job is a Helm <c>pre-install</c> and <c>pre-upgrade</c> hook, like the
    /// migration jobs that run before the apps get a new revision in Azure (#59): Helm creates the migrator's ConfigMap and
    /// Secret first, then the Job, waits for it to complete and only then installs or upgrades the APIs, so an API never
    /// starts against an old schema. One attempt (<c>backoffLimit: 0</c>) within
    /// <paramref name="timeoutSeconds"/>: a failed migration fails the release. Helm deletes the previous run's Job before a
    /// new one, so its logs stay until the next release.
    /// </summary>
    /// <typeparam name="T">The resource type.</typeparam>
    /// <param name="migrator">The migrator.</param>
    /// <param name="timeoutSeconds">How long the Job may run (<c>activeDeadlineSeconds</c>).</param>
    /// <returns>The migrator.</returns>
    public static IResourceBuilder<T> PublishAsKubernetesJob<T>(this IResourceBuilder<T> migrator, int timeoutSeconds)
        where T : IComputeResource
    {
        ArgumentNullException.ThrowIfNull(migrator);
        ArgumentOutOfRangeException.ThrowIfLessThan(timeoutSeconds, 1);

        return migrator.PublishAsKubernetesService(service =>
        {
            var template = service.Workload?.PodTemplate
                ?? throw new InvalidOperationException($"'{migrator.Resource.Name}' has no Kubernetes workload to turn into a Job.");
            template.Spec.RestartPolicy = "Never";

            var job = new KubernetesJob { Metadata = service.Workload.Metadata };
            job.Metadata.Name = $"{migrator.Resource.Name}-job";
            job.Spec.Template = template;
            job.Spec.BackoffLimit = 0;
            job.Spec.ActiveDeadlineSeconds = timeoutSeconds;
            AddHelmHook(job.Metadata, weight: "0");
            service.Workload = job;

            if (service.ConfigMap is not null)
            {
                AddHelmHook(service.ConfigMap.Metadata, MigratorConfigurationHookWeight);
            }

            if (service.Secret is not null)
            {
                AddHelmHook(service.Secret.Metadata, MigratorConfigurationHookWeight);
            }
        });
    }

    /// <summary>
    /// Gives an HTTP app of the Kubernetes target its probes: readiness on <see cref="CareBridgeHostingExtensions.ReadinessPath"/>
    /// (its database and broker) and liveness on <see cref="LivenessPath"/>, the endpoints <c>MapDefaultEndpoints</c> maps,
    /// on the container port of <paramref name="endpointName"/>. The Service sends traffic to a pod only once it is ready,
    /// and <c>helm install --wait</c> waits for that. A startup probe on <see cref="LivenessPath"/> gives a slow start up to
    /// five minutes before the liveness probe applies, so a busy node does not restart an app that is still starting.
    /// Set on the generated Deployment rather than with Aspire's <c>WithHttpProbe</c>, which would add a second health
    /// check next to the app's <c>WithHttpHealthCheck</c>.
    /// </summary>
    /// <typeparam name="T">The resource type.</typeparam>
    /// <param name="app">A context API or the BFF.</param>
    /// <param name="endpointName">Its HTTP endpoint, which names its container port.</param>
    /// <returns>The app.</returns>
    public static IResourceBuilder<T> WithKubernetesProbes<T>(this IResourceBuilder<T> app, string endpointName)
        where T : IComputeResource
    {
        ArgumentNullException.ThrowIfNull(app);
        ArgumentException.ThrowIfNullOrWhiteSpace(endpointName);

        return app.PublishAsKubernetesService(service =>
        {
            var containers = service.Workload?.PodTemplate.Spec.Containers
                ?? throw new InvalidOperationException($"'{app.Resource.Name}' has no Kubernetes workload to probe.");
            foreach (var container in containers)
            {
                container.StartupProbe = HttpProbe(LivenessPath, endpointName, initialDelaySeconds: 5, periodSeconds: 5, failureThreshold: 60);
                container.ReadinessProbe = HttpProbe(CareBridgeHostingExtensions.ReadinessPath, endpointName, initialDelaySeconds: 0, periodSeconds: 5);
                container.LivenessProbe = HttpProbe(LivenessPath, endpointName, initialDelaySeconds: 0, periodSeconds: 10);
            }
        });
    }

    private static ProbeV1 HttpProbe(string path, string portName, int initialDelaySeconds, int periodSeconds, int failureThreshold = 3) => new()
    {
        HttpGet = new HttpGetActionV1 { Path = path, Port = new Int32OrStringV1(portName) },
        InitialDelaySeconds = initialDelaySeconds,
        PeriodSeconds = periodSeconds,
        TimeoutSeconds = 5,
        FailureThreshold = failureThreshold,
    };

    /// <summary>The liveness probe path that <c>MapDefaultEndpoints</c> in ServiceDefaults maps.</summary>
    public const string LivenessPath = "/health/live";

    /// <summary>The writable directory of a workload with a read-only root filesystem: an <c>emptyDir</c> volume.</summary>
    public const string TempPath = "/tmp";

    /// <summary>
    /// Runs a workload of the Kubernetes target under the restricted Pod Security Standard, the hardening the container
    /// image smoke tests already run every image with (scripts/ci/container-images.sh): not as root
    /// (<c>runAsNonRoot</c>; the images run as the numeric user 1654, <c>ContainerUser</c> in Directory.Build.targets, as
    /// does the Aspire dashboard's), no privilege escalation, no Linux capabilities, the runtime's default seccomp
    /// profile, and a read-only root filesystem with an <c>emptyDir</c> on <see cref="TempPath"/>, the only directory the
    /// apps write to.
    /// </summary>
    /// <typeparam name="T">The resource type.</typeparam>
    /// <param name="workload">A context API, the BFF, a migrator or the dashboard.</param>
    /// <returns>The workload.</returns>
    public static IResourceBuilder<T> WithKubernetesRestrictedSecurity<T>(this IResourceBuilder<T> workload)
        where T : IComputeResource
    {
        ArgumentNullException.ThrowIfNull(workload);
        return workload.PublishAsKubernetesService(ApplyRestrictedSecurity);
    }

    /// <summary>Applies <see cref="WithKubernetesRestrictedSecurity{T}"/> to a generated workload.</summary>
    /// <param name="service">The workload's Kubernetes resources.</param>
    public static void ApplyRestrictedSecurity(KubernetesResource service)
    {
        ArgumentNullException.ThrowIfNull(service);
        var spec = service.Workload?.PodTemplate.Spec
            ?? throw new InvalidOperationException("The resource has no Kubernetes workload to secure.");

        spec.SecurityContext ??= new PodSecurityContextV1();
        spec.SecurityContext.RunAsNonRoot = true;
        spec.SecurityContext.SeccompProfile = new SeccompProfileV1 { Type = "RuntimeDefault" };
        spec.AutomountServiceAccountToken = false;

        const string tempVolume = "tmp";
        if (!spec.Volumes.Any(volume => volume.Name == tempVolume))
        {
            spec.Volumes.Add(new VolumeV1 { Name = tempVolume, EmptyDir = new EmptyDirVolumeSourceV1() });
        }

        foreach (var container in spec.Containers)
        {
            container.SecurityContext ??= new SecurityContextV1();
            container.SecurityContext.RunAsNonRoot = true;
            container.SecurityContext.AllowPrivilegeEscalation = false;
            container.SecurityContext.ReadOnlyRootFilesystem = true;
            container.SecurityContext.Capabilities = new CapabilitiesV1();
            container.SecurityContext.Capabilities.Drop.Add("ALL");
            container.SecurityContext.SeccompProfile = new SeccompProfileV1 { Type = "RuntimeDefault" };
            if (!container.VolumeMounts.Any(mount => mount.MountPath == TempPath))
            {
                container.VolumeMounts.Add(new VolumeMountV1 { Name = tempVolume, MountPath = TempPath });
            }
        }
    }

    private static void AddHelmHook(ObjectMetaV1 metadata, string weight)
    {
        metadata.Annotations["helm.sh/hook"] = "pre-install,pre-upgrade";
        metadata.Annotations["helm.sh/hook-weight"] = weight;
        metadata.Annotations["helm.sh/hook-delete-policy"] = "before-hook-creation";
    }
}

/// <summary>A Kubernetes <c>batch/v1</c> Job, which the Aspire publisher does not model (17.0).</summary>
public sealed class KubernetesJob() : Workload("batch/v1", "Job")
{
    /// <summary>Gets or sets the Job's spec.</summary>
    [YamlMember(Alias = "spec")]
    public KubernetesJobSpec Spec { get; set; } = new();

    /// <inheritdoc />
    [YamlIgnore]
    public override PodTemplateSpecV1 PodTemplate => Spec.Template;
}

/// <summary>The spec of a <see cref="KubernetesJob"/>: the fields CareBridge sets.</summary>
public sealed class KubernetesJobSpec
{
    /// <summary>Gets or sets how many times a failed pod is retried.</summary>
    [YamlMember(Alias = "backoffLimit")]
    public int? BackoffLimit { get; set; }

    /// <summary>Gets or sets how long the Job may run, in seconds.</summary>
    [YamlMember(Alias = "activeDeadlineSeconds")]
    public int? ActiveDeadlineSeconds { get; set; }

    /// <summary>Gets or sets the pod template.</summary>
    [YamlMember(Alias = "template")]
    public PodTemplateSpecV1 Template { get; set; } = new();
}
