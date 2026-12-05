using System.Globalization;
using System.Net;
using System.Net.Http.Headers;
using System.Text.Json;
using System.Text.RegularExpressions;
using CareBridge.BuildingBlocks.Testing.Identity;
using CareBridge.Hosting;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Diagnostics.HealthChecks;

namespace CareBridge.AppHost.Tests;

/// <summary>
/// Starts the real AppHost (containers and services) and checks that every resource becomes healthy,
/// or, for run-to-completion resources such as the database migrators, finishes with exit code 0; then checks the
/// Keycloak realm, that the BFF starts a sign-in against that realm, that the device simulator's
/// readings land in monitoring and raise alerts there (#73), that a milestone care-management's scheduler marks missed
/// raises monitoring's alert through the Service Bus emulator (#71), that coordination turns that alert into a
/// follow-up task (#77), that completing the task as Cora completes the missed milestone in care-management, through
/// events only (#79), that insights puts that completion on the case's timeline from its own subscription (#86), and that
/// the audit context audited that completion and its hash chain verifies for Ava (#84).
/// </summary>
public sealed partial class AppHostSmokeTests(ITestOutputHelper output)
{
    private static readonly TimeSpan StartupTimeout = TimeSpan.FromMinutes(10);

    // The demo promise of #73: starting the simulator produces alerts within two minutes on a fresh environment.
    private static readonly TimeSpan FirstAlertTimeout = TimeSpan.FromMinutes(2);

    // Care-management's scheduler runs when its API starts; monitoring handles milestone-missed once it listens.
    private static readonly TimeSpan MissedMilestoneAlertTimeout = TimeSpan.FromMinutes(2);

    // #79: signing Cora in through the BFF and Keycloak, starting and completing the task, and the milestone's completion.
    private static readonly TimeSpan TaskCompletionTimeout = TimeSpan.FromMinutes(2);

    // Of that, the hop coordination -> outbox -> Service Bus emulator -> care-management's inbox -> the plan: seconds when
    // warm; the bound leaves room for the emulator on a loaded CI runner.
    private static readonly TimeSpan MilestoneCompletionTimeout = TimeSpan.FromMinutes(1);

    // #84: the same hop to the audit context's own subscription, then Ava's sign-in and the chain's verification.
    private static readonly TimeSpan AuditTimeout = TimeSpan.FromMinutes(2);

    // Resources that run once and exit instead of staying up.
    private static readonly HashSet<string> RunToCompletionResources = new(StringComparer.OrdinalIgnoreCase)
    {
        "bff-migrator",
        "care-management-migrator",
        "monitoring-migrator",
        "coordination-migrator",
        "notifications-migrator",
        "insights-migrator",
        "audit-migrator",
    };

    [Fact]
    public async Task AppHost_Starts_AllResourcesHealthy_KeycloakImportsTheRealm_TheBffSignsInThere_DeviceReadingsRaiseAlerts_AMissedMilestoneRaisesAnAlert_TheAlertBecomesATask_CompletingItCompletesTheMilestone_And_TheAuditLogVerifies()
    {
        var cancellationToken = TestContext.Current.CancellationToken;

        var appHost = await DistributedApplicationTestingBuilder.CreateAsync<Projects.CareBridge_AppHost>(
            [
                // The SPA needs `pnpm install`; the smoke test covers the .NET services and containers only.
                // AppHostBffModelTests checks how the SPA is wired.
                "--AppHost:IncludeWeb=false",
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

        // The demo reset (#99) runs only on demand: it would empty the tables this test writes to, so it stays NotStarted
        // here. AppHostDemoResetModelTests checks its wiring.
        var resources = appHost.Resources
            .Where(resource => resource is not ParameterResource)
            .Select(resource => resource.Name)
            .Where(name => name != "demo-reset")
            .Order(StringComparer.Ordinal)
            .ToList();

        output.WriteLine($"Waiting for {resources.Count} resources: {string.Join(", ", resources)}");

        try
        {
            await Task.WhenAll(resources.Select(name => WaitUntilReadyAsync(app, name, startup.Token)));
        }
        catch (Exception exception) when (exception is OperationCanceledException or Xunit.Sdk.XunitException)
        {
            // #276: when the stack does not come up, it is nearly always the Service Bus emulator, whose container log
            // is not in the test output otherwise. Its SQL Server's too: the emulator keeps its state there.
            await WriteLogTailAsync(app, "messaging-mssql", cancellationToken);
            await WriteLogTailAsync(app, "messaging", cancellationToken);
            throw;
        }

        foreach (var name in resources)
        {
            Assert.True(app.ResourceNotifications.TryGetCurrentState(name, out var resourceEvent));
            var snapshot = resourceEvent.Snapshot;
            output.WriteLine($"{name,-28} state={snapshot.State?.Text,-10} health={snapshot.HealthStatus?.ToString() ?? "-",-9} exit={snapshot.ExitCode?.ToString(CultureInfo.InvariantCulture) ?? "-"}{(snapshot.IsHidden ? " (hidden)" : string.Empty)}");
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

        // #79, the last hop, closing the loop through events only: Cora signs in through the BFF (Keycloak's real login
        // form, as a browser does), starts and completes the follow-up task through coordination's API, and coordination
        // publishes task-completed with the milestone's id. Care-management consumes it from its own subscription and
        // completes the missed milestone late. No context calls another: the test only watches care-management's API.
        using var loop = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        loop.CancelAfter(TaskCompletionTimeout);
        var taskId = Guid.Parse(CreatedTaskId().Match(task).Groups["id"].Value, CultureInfo.InvariantCulture);
        using var cora = await SignInThroughTheBffAsync(app, appHost, "cora", loop.Token);

        using var read = await SendAsync(cora, HttpMethod.Get, $"/api/coordination/v1/tasks/{taskId}", null, loop.Token);
        var followUp = await ReadJsonAsync(read, HttpStatusCode.OK, loop.Token);
        var milestoneId = followUp.GetProperty("milestoneId").GetGuid();
        var caseId = followUp.GetProperty("caseId").GetGuid();
        Assert.Equal("missedMilestoneFollowUp", followUp.GetProperty("type").GetString());

        using var started = await SendAsync(cora, HttpMethod.Post, $"/api/coordination/v1/tasks/{taskId}:start", read.Headers.ETag, loop.Token);
        _ = await ReadJsonAsync(started, HttpStatusCode.OK, loop.Token);
        using var completed = await SendAsync(cora, HttpMethod.Post, $"/api/coordination/v1/tasks/{taskId}:complete", started.Headers.ETag, loop.Token);
        Assert.Equal("completed", (await ReadJsonAsync(completed, HttpStatusCode.OK, loop.Token)).GetProperty("status").GetString());
        output.WriteLine($"coordination: Cora completed task {taskId} for milestone {milestoneId} of case {caseId}");

        // The milestone was Missed when the alert was raised; its completion can only come from task-completed, the one
        // way a task becomes a milestone's source. The outbox, the emulator and the inbox take a few seconds.
        using var milestones = CancellationTokenSource.CreateLinkedTokenSource(loop.Token);
        milestones.CancelAfter(MilestoneCompletionTimeout);
        var milestone = await WaitForMilestoneCompletedAsync(cora, caseId, milestoneId, milestones.Token);
        Assert.Equal("task", milestone.GetProperty("completedBy").GetProperty("kind").GetString());
        Assert.Equal(taskId, milestone.GetProperty("completedBy").GetProperty("referenceId").GetGuid());
        output.WriteLine($"care-management: milestone {milestoneId} completed late by task {taskId}");
        output.WriteLine($"care-management: {await WaitForLogAsync(app, "care-management", $"completed milestone {milestoneId}", milestones.Token)}");

        // #86: insights consumed the same task-completed from its own subscription, archived it and put it on the case's
        // timeline, which Cora reads through the BFF. Insights never calls coordination: the entry can only come from the
        // event.
        using var insights = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        insights.CancelAfter(MilestoneCompletionTimeout);
        await WaitForTimelineEntryAsync(cora, caseId, "task-completed", taskId, insights.Token);
        output.WriteLine($"insights: task-completed of task {taskId} is on the timeline of case {caseId}");

        // #84: the audit context reads every topic from its own "audit" subscription, connected to its database as the
        // append-only login the migrator created. Ava (Compliance Auditor, audit.read and audit.verify) finds the task's
        // completion in the case's audit trail through the BFF, and the hash chain of the whole log verifies.
        using var auditing = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        auditing.CancelAfter(AuditTimeout);
        using var ava = await SignInThroughTheBffAsync(app, appHost, "ava", auditing.Token);
        var completion = await WaitForAuditRecordAsync(ava, caseId, "carebridge.coordination.task-completed", auditing.Token);
        Assert.Equal(taskId, completion.GetProperty("subjectId").GetGuid());
        output.WriteLine($"audit: record {completion.GetProperty("sequence").GetInt64()} is the completion of task {taskId}");

        using var verify = await SendAsync(ava, HttpMethod.Get, "/api/audit/v1/audit-records:verify", null, auditing.Token);
        var chain = await ReadJsonAsync(verify, HttpStatusCode.OK, auditing.Token);
        Assert.Equal("intact", chain.GetProperty("status").GetString());
        Assert.True(chain.GetProperty("recordCount").GetInt64() > 0);
        output.WriteLine($"audit: chain intact, {chain.GetProperty("recordCount").GetInt64()} records, last {chain.GetProperty("lastSequence").GetInt64()}");
    }

    /// <summary>Polls insights' timeline of a case through the BFF until it has an entry of the event type for the task.</summary>
    private async Task WaitForTimelineEntryAsync(HttpClient bff, Guid caseId, string eventType, Guid taskId, CancellationToken cancellationToken)
    {
        var seen = 0;
        try
        {
            while (true)
            {
                using var response = await SendAsync(bff, HttpMethod.Get, $"/api/insights/v1/insights/cases/{caseId}/timeline?category=task&pageSize=100", null, cancellationToken);
                var items = (await ReadJsonAsync(response, HttpStatusCode.OK, cancellationToken)).GetProperty("items");
                seen = items.GetArrayLength();
                if (items.EnumerateArray().Any(entry =>
                    entry.GetProperty("eventType").GetString() == eventType
                    && entry.GetProperty("taskId").ValueKind == JsonValueKind.String
                    && entry.GetProperty("taskId").GetGuid() == taskId))
                {
                    return;
                }

                await Task.Delay(TimeSpan.FromSeconds(1), cancellationToken);
            }
        }
        catch (OperationCanceledException)
        {
            output.WriteLine($"insights: the timeline of case {caseId} has {seen} task entries, none {eventType} of task {taskId}");
            throw;
        }
    }

    /// <summary>Polls the audit trail of a case through the BFF until it has a record of the event type.</summary>
    private async Task<JsonElement> WaitForAuditRecordAsync(HttpClient bff, Guid caseId, string eventType, CancellationToken cancellationToken)
    {
        var seen = 0;
        try
        {
            while (true)
            {
                using var response = await SendAsync(
                    bff, HttpMethod.Get, $"/api/audit/v1/audit-records?caseId={caseId}&eventType={eventType}", null, cancellationToken);
                var items = (await ReadJsonAsync(response, HttpStatusCode.OK, cancellationToken)).GetProperty("items");
                seen = items.GetArrayLength();
                if (seen > 0)
                {
                    return items[0].Clone();
                }

                await Task.Delay(TimeSpan.FromSeconds(1), cancellationToken);
            }
        }
        catch (OperationCanceledException)
        {
            output.WriteLine($"audit: no {eventType} record of case {caseId} yet ({seen} found)");
            throw;
        }
    }

    /// <summary>
    /// Signs a demo persona in as a browser does: <c>/bff/login</c>, Keycloak's login form with the persona's generated
    /// password (the AppHost's secret parameter, never a literal), then the BFF's <c>/signin-oidc</c>. Returns a client
    /// with the BFF's session cookie.
    /// </summary>
    private async Task<HttpClient> SignInThroughTheBffAsync(
        DistributedApplication app, IDistributedApplicationTestingBuilder appHost, string userName, CancellationToken cancellationToken)
    {
        var persona = CareBridgeIdentityHostingExtensions.Personas.Single(account => account.UserName == userName);
        var password = await appHost.Resources.OfType<ParameterResource>()
            .Single(parameter => parameter.Name == persona.PasswordParameterName)
            .GetValueAsync(cancellationToken)
            ?? throw new InvalidOperationException($"The password parameter of '{userName}' has no value.");

#pragma warning disable CA2000 // The HttpClient owns and disposes the handler.
        var bff = new HttpClient(
            new HttpClientHandler
            {
                AllowAutoRedirect = false,
                CookieContainer = new CookieContainer(),
                // The ASP.NET Core development certificate; the test accepts it on loopback only, trusted or not.
                ServerCertificateCustomValidationCallback = (request, _, _, _) => request.RequestUri is { IsLoopback: true },
            },
            disposeHandler: true)
        {
            BaseAddress = app.GetEndpoint("bff", "https"),
        };
#pragma warning restore CA2000

        using var login = await bff.GetAsync(new Uri("/bff/login", UriKind.Relative), cancellationToken);
        Assert.Equal(HttpStatusCode.Redirect, login.StatusCode);
        var authorizationUrl = login.Headers.Location ?? throw new InvalidOperationException("/bff/login did not redirect.");

        // The Keycloak side of the browser. The BFF redeems the code itself, so no client secret is needed here.
        using var keycloak = new OidcLoginClient(
            new Uri(authorizationUrl, $"/realms/{CareBridgeIdentityHostingExtensions.RealmName}"),
            CareBridgeIdentityHostingExtensions.BffClientId,
            clientSecret: string.Empty,
            new Uri(bff.BaseAddress!, "/signin-oidc"));
        using var submitted = await keycloak.SubmitCredentialsAsync(authorizationUrl, userName, password, cancellationToken);
        Assert.Equal(HttpStatusCode.Found, submitted.StatusCode);
        var callback = submitted.Headers.Location ?? throw new InvalidOperationException("The login form did not redirect.");

        using var signedIn = await bff.GetAsync(new Uri(callback.PathAndQuery, UriKind.Relative), cancellationToken);
        output.WriteLine($"bff: {userName} signed in -> {(int)signedIn.StatusCode}");
        Assert.Equal(HttpStatusCode.Redirect, signedIn.StatusCode);
        return bff;
    }

    /// <summary>Polls care-management's care plan through the BFF until the milestone is Completed.</summary>
    private async Task<JsonElement> WaitForMilestoneCompletedAsync(HttpClient bff, Guid caseId, Guid milestoneId, CancellationToken cancellationToken)
    {
        string? last = null;
        try
        {
            while (true)
            {
                using var response = await SendAsync(bff, HttpMethod.Get, $"/api/care-management/v1/cases/{caseId}/care-plan", null, cancellationToken);
                var plan = await ReadJsonAsync(response, HttpStatusCode.OK, cancellationToken);
                var milestone = plan.GetProperty("milestones").EnumerateArray().Single(candidate => candidate.GetProperty("id").GetGuid() == milestoneId);
                last = milestone.GetProperty("status").GetString();
                if (last == "completed")
                {
                    return milestone.Clone();
                }

                await Task.Delay(TimeSpan.FromSeconds(1), cancellationToken);
            }
        }
        catch (OperationCanceledException)
        {
            output.WriteLine($"care-management: milestone {milestoneId} is still {last ?? "unread"}");
            throw;
        }
    }

    /// <summary>Sends an API request through the BFF, with the <c>X-CSRF</c> header it requires and an optional <c>If-Match</c>.</summary>
    private static async Task<HttpResponseMessage> SendAsync(
        HttpClient bff, HttpMethod method, string path, EntityTagHeaderValue? ifMatch, CancellationToken cancellationToken)
    {
        using var request = new HttpRequestMessage(method, new Uri(path, UriKind.Relative));
        request.Headers.Add("X-CSRF", "1");
        if (ifMatch is not null)
        {
            request.Headers.IfMatch.Add(ifMatch);
        }

        return await bff.SendAsync(request, cancellationToken);
    }

    private static async Task<JsonElement> ReadJsonAsync(HttpResponseMessage response, HttpStatusCode expected, CancellationToken cancellationToken)
    {
        var body = await response.Content.ReadAsStringAsync(cancellationToken);
        Assert.True(response.StatusCode == expected, $"{response.RequestMessage?.Method} {response.RequestMessage?.RequestUri?.AbsolutePath} answered {(int)response.StatusCode}: {body}");
        return JsonElement.Parse(body);
    }

    [GeneratedRegex("Created task (?<id>[0-9a-fA-F-]{36})")]
    private static partial Regex CreatedTaskId();

    // The emulator logs its SQL connection string, password included, when it sets up its databases.
    [GeneratedRegex(@"\b((?:Password|Pwd)\s*=\s*)[^;'""\s]+", RegexOptions.IgnoreCase)]
    private static partial Regex PasswordValue();

    /// <summary>Writes a resource's last log lines (a container's console output) to the test output, passwords masked.</summary>
    private async Task WriteLogTailAsync(DistributedApplication app, string name, CancellationToken cancellationToken, int lines = 80)
    {
        var resource = app.Services.GetRequiredService<DistributedApplicationModel>().Resources.SingleOrDefault(r => r.Name == name);
        if (resource is null)
        {
            return;
        }

        // WatchAsync replays what the resource has logged so far, then waits for more: stop shortly after the replay.
        var tail = new Queue<string>();
        using var replay = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        replay.CancelAfter(TimeSpan.FromSeconds(5));
        try
        {
            await foreach (var batch in app.Services.GetRequiredService<ResourceLoggerService>().WatchAsync(resource).WithCancellation(replay.Token))
            {
                foreach (var line in batch)
                {
                    tail.Enqueue(line.Content);
                    if (tail.Count > lines)
                    {
                        tail.Dequeue();
                    }
                }
            }
        }
        catch (OperationCanceledException) when (!cancellationToken.IsCancellationRequested)
        {
            // The replay is over.
        }

        output.WriteLine($"--- The last {tail.Count} lines of {name}'s log ---");
        foreach (var line in tail)
        {
            output.WriteLine($"{name}: {PasswordValue().Replace(line, "$1***")}");
        }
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
