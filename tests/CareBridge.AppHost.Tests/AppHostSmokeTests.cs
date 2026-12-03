using System.Globalization;
using System.Net;
using Microsoft.Extensions.Diagnostics.HealthChecks;

namespace CareBridge.AppHost.Tests;

/// <summary>
/// Starts the real AppHost (containers and services) and checks that every resource becomes healthy,
/// or, for run-to-completion resources such as the database migrators, finishes with exit code 0; then checks the
/// legacy gateway, the Keycloak realm and that the BFF starts a sign-in against that realm.
/// </summary>
public sealed class AppHostSmokeTests(ITestOutputHelper output)
{
    private static readonly TimeSpan StartupTimeout = TimeSpan.FromMinutes(10);

    // Resources that run once and exit instead of staying up.
    private static readonly HashSet<string> RunToCompletionResources = new(StringComparer.OrdinalIgnoreCase)
    {
        "legacy-db-migrator",
        "bff-migrator",
        "care-management-migrator",
        "monitoring-migrator",
    };

    [Fact]
    public async Task AppHost_Starts_AllResourcesHealthy_LegacyGatewayServesLists_KeycloakImportsTheRealm_And_TheBffSignsInThere()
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
        // and care plans are no longer there: the care-management context serves them (#68).
        using var gateway = app.CreateHttpClient("legacy-gateway", "http");
        foreach (var path in new[] { "/api/tasks", "/api/alerts", "/api/audit" })
        {
            using var response = await gateway.GetAsync(new Uri(path, UriKind.Relative), startup.Token);
            output.WriteLine($"GET {path} -> {(int)response.StatusCode}");
            Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        }

        using (var retired = await gateway.GetAsync(new Uri("/api/cases", UriKind.Relative), startup.Token))
        {
            output.WriteLine($"GET /api/cases -> {(int)retired.StatusCode}");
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
