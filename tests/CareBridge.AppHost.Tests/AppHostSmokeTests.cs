using System.Globalization;
using System.Net;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Diagnostics.HealthChecks;

namespace CareBridge.AppHost.Tests;

/// <summary>
/// Starts the real AppHost (containers and services) and checks that every resource becomes healthy,
/// or, for run-to-completion resources such as the database migrators, finishes with exit code 0; then checks the
/// legacy gateway, the Keycloak realm, that the BFF starts a sign-in against that realm, that the device simulator's
/// readings land in monitoring and raise alerts there (#73), that a milestone care-management's scheduler marks missed
/// raises monitoring's alert through the Service Bus emulator (#71), and that coordination turns that alert into a
/// follow-up task (#77).
/// </summary>
public sealed class AppHostSmokeTests(ITestOutputHelper output)
{
    private static readonly TimeSpan StartupTimeout = TimeSpan.FromMinutes(10);

    // The demo promise of #73: starting the simulator produces alerts within two minutes on a fresh environment.
    private static readonly TimeSpan FirstAlertTimeout = TimeSpan.FromMinutes(2);

    // Care-management's scheduler runs when its API starts; monitoring handles milestone-missed once it listens.
    private static readonly TimeSpan MissedMilestoneAlertTimeout = TimeSpan.FromMinutes(2);

    // Resources that run once and exit instead of staying up.
    private static readonly HashSet<string> RunToCompletionResources = new(StringComparer.OrdinalIgnoreCase)
    {
        "legacy-db-migrator",
        "bff-migrator",
        "care-management-migrator",
        "monitoring-migrator",
        "coordination-migrator",
        "notifications-migrator",
    };

    [Fact]
    public async Task AppHost_Starts_AllResourcesHealthy_LegacyGatewayServesLists_KeycloakImportsTheRealm_TheBffSignsInThere_DeviceReadingsRaiseAlerts_AMissedMilestoneRaisesAnAlert_And_TheAlertBecomesATask()
    {
        var cancellationToken = TestContext.Current.CancellationToken;

        var appHost = await DistributedApplicationTestingBuilder.CreateAsync<Projects.CareBridge_AppHost>(
            [
                // The SPAs need `pnpm install` / `npm install`; the smoke test covers the .NET services and containers
                // only. AppHostModelTests checks how the v2 SPA is wired.
                "--AppHost:IncludeWeb=false",
                "--AppHost:IncludeLegacyUi=false",
                // Throwaway containers: no Docker volumes, so generated passwords never meet stale data.
                "--AppHost:PersistData=false",
                // Opt-in otherwise (WithExplicitStart): started here, so its client credentials against the real realm
                // and monitoring's machine-client trust are exercised end to end.
                "--AppHost:StartDeviceSimulator=true",
            ],
            cancellationToken);

        await using var app = await appHost.BuildAsync(cancellationToken);

        using var startup = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        startup.CancelAfter(StartupTimeout);

        await app.StartAsync(startup.Token);

        var resources = appHost.Resources
            .Where(resource => resource is not ParameterResource)
            .Select(resource => resource.Name)
            .Order(StringComparer.Ordinal)
            .ToList();

        output.WriteLine($"Waiting for {resources.Count} resources: {string.Join(", ", resources)}");

        await Task.WhenAll(resources.Select(name => WaitUntilReadyAsync(app, name, startup.Token)));

        foreach (var name in resources)
        {
            Assert.True(app.ResourceNotifications.TryGetCurrentState(name, out var resourceEvent));
            var snapshot = resourceEvent.Snapshot;
            output.WriteLine($"{name,-28} state={snapshot.State?.Text,-10} health={snapshot.HealthStatus?.ToString() ?? "-",-9} exit={snapshot.ExitCode?.ToString(CultureInfo.InvariantCulture) ?? "-"}{(snapshot.IsHidden ? " (hidden)" : string.Empty)}");
        }

        // Legacy UI flows go through the legacy gateway; the list endpoints prove gateway -> service -> SQL works. Cases
        // and care plans are no longer there: the care-management context serves them (#68). Neither are observations
        // and alerts: the monitoring context serves them (#76).
        using var gateway = app.CreateHttpClient("legacy-gateway", "http");
        foreach (var path in new[] { "/api/tasks", "/api/dashboard/summary", "/api/audit" })
        {
            using var response = await gateway.GetAsync(new Uri(path, UriKind.Relative), startup.Token);
            output.WriteLine($"GET {path} -> {(int)response.StatusCode}");
            Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        }

        foreach (var path in new[] { "/api/cases", "/api/alerts", $"/api/cases/{Guid.NewGuid()}/observations" })
        {
            using var retired = await gateway.GetAsync(new Uri(path, UriKind.Relative), startup.Token);
            output.WriteLine($"GET {path} -> {(int)retired.StatusCode}");
            Assert.Equal(HttpStatusCode.NotFound, retired.StatusCode);
        }

        // Keycloak imported the CareBridge realm (infra/keycloak/carebridge-realm.json, #48): its discovery document
        // exists. tests/Identity.Integration.Tests signs the personas in against the same realm file.
        using var keycloak = app.CreateHttpClient("keycloak", "http");
        using var discovery = await keycloak.GetAsync(
            new Uri("/realms/carebridge/.well-known/openid-configuration", UriKind.Relative), startup.Token);
        output.WriteLine($"GET carebridge realm discovery -> {(int)discovery.StatusCode}");
        Assert.Equal(HttpStatusCode.OK, discovery.StatusCode);

        // The BFF (#49) starts the sign-in at its fixed HTTPS URL: /bff/login redirects the browser to the realm's
        // authorization endpoint. That needs the BFF to read the realm's discovery document over its backchannel and
        // Keycloak to accept the pushed authorization request, whose redirect URI must be the registered BffUrl.
        using var handler = new HttpClientHandler
        {
            AllowAutoRedirect = false,
            // The ASP.NET Core development certificate; the test accepts it on loopback only, trusted or not.
            ServerCertificateCustomValidationCallback = (request, _, _, _) => request.RequestUri is { IsLoopback: true },
        };
        using var bff = new HttpClient(handler) { BaseAddress = app.GetEndpoint("bff", "https") };
        using var login = await bff.GetAsync(new Uri("/bff/login", UriKind.Relative), startup.Token);
        output.WriteLine($"GET /bff/login -> {(int)login.StatusCode} {login.Headers.Location?.GetLeftPart(UriPartial.Path)}");
        Assert.Equal(HttpStatusCode.Redirect, login.StatusCode);
        Assert.Contains("/realms/carebridge/protocol/openid-connect/auth", login.Headers.Location?.AbsolutePath, StringComparison.Ordinal);

        // The device simulator (#73) got a client credentials token from the realm and monitoring stored its first batch
        // (POST /api/v1/observations:batch answered 2xx): it logs "Stored a batch" only then. A token without the
        // Observations.Ingest role, or a monitoring that does not trust the client, would be logged as refused instead.
        // The readings then raise alerts within the same two minutes: rule evaluation runs after the batch is stored, and
        // the deteriorating heart-failure scenario crosses the SpO2 and weight-gain rules early in its cycle. Seeded
        // readings bypass evaluation, so every rule alert in a fresh environment comes from the simulator.
        using var demo = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        demo.CancelAfter(FirstAlertTimeout);
        var stored = await WaitForLogAsync(app, "device-simulator", "Stored a batch", demo.Token);
        output.WriteLine($"device-simulator: {stored}");
        // A rule alert logs "Raised alert {id}: rule {ruleId}"; a missed-milestone alert logs "... for missed milestone",
        // so matching ": rule " counts only the alerts the simulator's readings raised.
        var raised = await WaitForLogAsync(app, "monitoring", ": rule ", demo.Token);
        output.WriteLine($"monitoring: {raised}");

        // #71 across both contexts: care-management's demo caseload has an on-hold case whose earliest milestones are
        // past their grace period, so the milestone scheduler marks them missed on its first run and publishes
        // milestone-missed through its outbox; monitoring consumes it from its own subscription on the emulator and
        // raises the alert (MilestoneMissedHandler logs it once it has saved the alert). The fake-clock halves are
        // CareManagement.Integration.Tests (the scheduler at an explicit instant) and Monitoring.Integration.Tests.
        using var missedMilestone = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        missedMilestone.CancelAfter(MissedMilestoneAlertTimeout);
        var missed = await WaitForLogAsync(app, "monitoring", "for missed milestone", missedMilestone.Token);
        output.WriteLine($"monitoring: {missed}");

        // #77, the third hop: coordination consumes that alert-raised from its own subscription and creates the follow-up
        // task (AlertRaisedHandler logs "Created task {id} for alert {id} (MissedMilestone, High) of case {id}." once it
        // has saved it). Coordination.Integration.Tests covers the consumer on the emulator in isolation.
        var task = await WaitForLogAsync(app, "coordination", "(MissedMilestone, ", missedMilestone.Token);
        output.WriteLine($"coordination: {task}");
    }

    private async Task<string> WaitForLogAsync(DistributedApplication app, string name, string text, CancellationToken cancellationToken)
    {
        // Keep the resource's last lines, so a timeout shows what it logged instead (a refused token, an unreachable API).
        // Watch the resource rather than its name: a project's logs are kept under its instance's name (with a suffix).
        var seen = new Queue<string>();
        var resource = app.Services.GetRequiredService<DistributedApplicationModel>().Resources.Single(r => r.Name == name);
        var logs = app.Services.GetRequiredService<ResourceLoggerService>();
        try
        {
            await foreach (var batch in logs.WatchAsync(resource).WithCancellation(cancellationToken))
            {
                foreach (var line in batch)
                {
                    if (line.Content.Contains(text, StringComparison.Ordinal))
                    {
                        return line.Content;
                    }

                    seen.Enqueue(line.Content);
                    if (seen.Count > 40)
                    {
                        seen.Dequeue();
                    }
                }
            }
        }
        catch (OperationCanceledException)
        {
            foreach (var line in seen)
            {
                output.WriteLine($"{name}: {line}");
            }

            throw;
        }

        throw new InvalidOperationException($"{name} stopped logging before '{text}'.");
    }

    private static async Task WaitUntilReadyAsync(DistributedApplication app, string name, CancellationToken cancellationToken)
    {
        // Stop waiting as soon as the resource is healthy, has stopped (successfully or not) or is an internal,
        // hidden resource such as Aspire's coordinated .NET build; then assert on the state it reached.
        var resourceEvent = await app.ResourceNotifications.WaitForResourceAsync(
            name,
            e => e.Snapshot.IsHidden
                || KnownResourceStates.TerminalStates.Contains(e.Snapshot.State?.Text)
                || (e.Snapshot.State?.Text == KnownResourceStates.Running && e.Snapshot.HealthStatus == HealthStatus.Healthy),
            cancellationToken);

        var snapshot = resourceEvent.Snapshot;
        if (snapshot.IsHidden)
        {
            return;
        }

        if (RunToCompletionResources.Contains(name))
        {
            Assert.True(
                snapshot.State?.Text == KnownResourceStates.Finished && snapshot.ExitCode == 0,
                $"{name} should finish with exit code 0 but is {snapshot.State?.Text} (exit code {snapshot.ExitCode}).");
            return;
        }

        Assert.True(
            snapshot.State?.Text == KnownResourceStates.Running && snapshot.HealthStatus == HealthStatus.Healthy,
            $"{name} should be running and healthy but is {snapshot.State?.Text} ({snapshot.HealthStatus}).");
    }
}
