using System.Diagnostics;
using System.Net;
using System.Net.Http.Json;
using Bff.Tests.Infrastructure;
using CareBridge.Bff.Proxy;
using CareBridge.BuildingBlocks.Testing.Auth;
using CareBridge.BuildingBlocks.Testing.Waiting;
using CareBridge.ServiceDefaults.Chaos;
using Microsoft.AspNetCore.Mvc;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Options;
using Polly.CircuitBreaker;
using Yarp.ReverseProxy.Forwarder;

namespace Bff.Tests;

/// <summary>
/// A BFF in the Testing environment with chaos on but injecting nothing yet, a short context timeout and a circuit breaker
/// that opens when at least 60 % of at least three calls failed (#92). The tests turn the injection on and off through configuration, as an
/// operator of the local stack would.
/// </summary>
public class ChaosBffHost : BffHost
{
    /// <summary>The context timeout.</summary>
    public static readonly TimeSpan Timeout = TimeSpan.FromMilliseconds(500);

    /// <summary>How long an open circuit answers 503.</summary>
    public static readonly TimeSpan BreakDuration = TimeSpan.FromSeconds(2);

    /// <inheritdoc />
    protected override string HostEnvironment => CareBridgeChaosOptions.TestingEnvironment;

    /// <inheritdoc />
    protected override IReadOnlyDictionary<string, string?> Settings { get; } = new Dictionary<string, string?>
    {
        ["Chaos:Enabled"] = "true",
        ["Bff:Resilience:Timeout"] = Timeout.ToString("c", System.Globalization.CultureInfo.InvariantCulture),
        ["Bff:Resilience:FailureRatio"] = "0.6",
        ["Bff:Resilience:MinimumThroughput"] = "3",
        ["Bff:Resilience:SamplingDuration"] = "00:00:30",
        ["Bff:Resilience:BreakDuration"] = BreakDuration.ToString("c", System.Globalization.CultureInfo.InvariantCulture),
    };

    /// <summary>Changes chaos settings at run time and reloads the configuration, as a changed setting does.</summary>
    /// <param name="values">The <c>Chaos:*</c> settings.</param>
    public void SetChaos(params (string Key, string Value)[] values)
    {
        var configuration = (IConfigurationRoot)Factory.Services.GetRequiredService<IConfiguration>();
        foreach (var (key, value) in values)
        {
            configuration[$"{CareBridgeChaosOptions.SectionName}:{key}"] = value;
        }

        configuration.Reload();
    }

    /// <summary>Gets the chaos options the strategies read now.</summary>
    public CareBridgeChaosOptions Chaos => Factory.Services.GetRequiredService<IOptionsMonitor<CareBridgeChaosOptions>>().CurrentValue;

    /// <summary>Gets the circuit state of a context.</summary>
    /// <param name="context">The context name.</param>
    /// <returns>The state.</returns>
    public CircuitState Circuit(string context) => Factory.Services.GetRequiredService<ContextCircuitBreakers>().For(context).State.CircuitState;
}

/// <summary>A second, independent chaos BFF, so each scenario starts with closed circuits.</summary>
public sealed class FaultingChaosBffHost : ChaosBffHost;

/// <summary>
/// Resilience scenario 3 of #92, a slow downstream behind the BFF's circuit breaker (test strategy layer 15): Polly's
/// chaos latency makes the care-management context answer slower than <c>Bff:Resilience:Timeout</c>. The BFF answers 504
/// ProblemDetails after the timeout, then opens the context's circuit and answers 503 ProblemDetails with
/// <c>Retry-After</c> at once, without calling the context; once the context is healthy again, the first call after the
/// break closes the circuit.
/// </summary>
public sealed class SlowContextTests(ChaosBffHost host) : IClassFixture<ChaosBffHost>
{
    private static readonly string Context = BffFactory.ContextName;

    [Fact]
    public async Task ASlowContext_TimesOut_OpensItsCircuit_GetsFast503ProblemDetails_AndRecoversWhenHealthy()
    {
        using var session = await host.Factory.SignInAsync(Personas.Cora);
        using (var healthy = await session.Browser.GetApiAsync($"/api/{Context}/cases"))
        {
            healthy.StatusCode.ShouldBe(HttpStatusCode.OK, "chaos is on but injects nothing yet");
        }

        // The context becomes slow: every call takes 5 s, ten times the BFF's timeout.
        host.SetChaos(("LatencyInjectionRate", "1"), ("Latency", "00:00:05"));
        host.Chaos.LatencyInjectionRate.ShouldBe(1);

        for (var call = 0; call < 2; call++)
        {
            var stopwatch = Stopwatch.StartNew();
            using var timedOut = await session.Browser.GetApiAsync($"/api/{Context}/cases");
            stopwatch.Stop();

            timedOut.StatusCode.ShouldBe(HttpStatusCode.GatewayTimeout);
            var problem = await ReadProblemAsync(timedOut);
            problem.Title.ShouldBe("Service timed out");
            problem.Extensions.ShouldContainKey("traceId");
            stopwatch.Elapsed.ShouldBeLessThan(TimeSpan.FromSeconds(4), "the BFF gives up after its timeout, not after the context's 5 s");
        }

        host.Circuit(Context).ShouldBe(CircuitState.Open, "two failures out of three calls reach the 0.6 ratio");

        // Open: the BFF answers at once, without calling the context.
        var fast = Stopwatch.StartNew();
        using (var rejected = await session.Browser.GetApiAsync($"/api/{Context}/cases"))
        {
            fast.Stop();
            rejected.StatusCode.ShouldBe(HttpStatusCode.ServiceUnavailable);
            (await ReadProblemAsync(rejected)).Title.ShouldBe("Service temporarily unavailable");
            rejected.Headers.RetryAfter.ShouldNotBeNull().Delta.ShouldNotBeNull().ShouldBeInRange(TimeSpan.FromSeconds(1), ChaosBffHost.BreakDuration);
            rejected.Headers.CacheControl.ShouldNotBeNull().NoStore.ShouldBeTrue();
            fast.Elapsed.ShouldBeLessThan(ChaosBffHost.Timeout, "an open circuit fails fast");
        }

        // The context recovers. Until the break is over the circuit still answers 503; then a trial call closes it.
        host.SetChaos(("LatencyInjectionRate", "0"));
        using (var stillOpen = await session.Browser.GetApiAsync($"/api/{Context}/cases"))
        {
            stillOpen.StatusCode.ShouldBe(HttpStatusCode.ServiceUnavailable);
        }

        var recovered = await Eventually.ReturnsAsync(
            async _ => await session.Browser.GetApiAsync($"/api/{Context}/cases"),
            response => response.StatusCode == HttpStatusCode.OK,
            ChaosBffHost.BreakDuration * 5,
            "the circuit closes after the break",
            TimeSpan.FromMilliseconds(250),
            TestContext.Current.CancellationToken);
        recovered.Dispose();
        host.Circuit(Context).ShouldBe(CircuitState.Closed);

        using var after = await session.Browser.GetApiAsync($"/api/{Context}/cases");
        after.StatusCode.ShouldBe(HttpStatusCode.OK);
        (await after.ReadEchoAsync()).Path.ShouldBe("/api/cases");
    }

    private static async Task<ProblemDetails> ReadProblemAsync(HttpResponseMessage response)
    {
        response.Content.Headers.ContentType?.MediaType.ShouldBe("application/problem+json");
        return (await response.Content.ReadFromJsonAsync<ProblemDetails>(TestContext.Current.CancellationToken)).ShouldNotBeNull();
    }
}

/// <summary>
/// The other two faults Polly's chaos strategies inject in front of a context, through the same BFF pipeline: a refused
/// connection is a 502 ProblemDetails, and the context's own 503 passes through unchanged; both count as failures.
/// </summary>
public sealed class FaultingContextTests(FaultingChaosBffHost host) : IClassFixture<FaultingChaosBffHost>
{
    [Fact]
    public async Task AnUnreachableContext_Gets502ProblemDetails_AndItsOwn503PassesThrough_BothOpenTheCircuit()
    {
        using var session = await host.Factory.SignInAsync(Personas.Omar);

        host.SetChaos(("FaultInjectionRate", "1"));
        using (var unreachable = await session.Browser.GetApiAsync($"/api/{BffFactory.SecondContextName}/alerts"))
        {
            unreachable.StatusCode.ShouldBe(HttpStatusCode.BadGateway);
            unreachable.Content.Headers.ContentType?.MediaType.ShouldBe("application/problem+json");
            (await unreachable.Content.ReadFromJsonAsync<ProblemDetails>(TestContext.Current.CancellationToken)).ShouldNotBeNull()
                .Title.ShouldBe("Service unreachable");
        }

        host.SetChaos(("FaultInjectionRate", "0"), ("OutcomeInjectionRate", "1"), ("OutcomeStatusCode", "503"));
        for (var call = 0; call < 2; call++)
        {
            using var unavailable = await session.Browser.GetApiAsync($"/api/{BffFactory.SecondContextName}/alerts");
            unavailable.StatusCode.ShouldBe(HttpStatusCode.ServiceUnavailable, "the context's answer, not the BFF's");
            unavailable.Headers.RetryAfter.ShouldBeNull();
        }

        host.Circuit(BffFactory.SecondContextName).ShouldBe(CircuitState.Open);
        host.Circuit(BffFactory.ContextName).ShouldBe(CircuitState.Closed, "each context has its own circuit");
        host.SetChaos(("OutcomeInjectionRate", "0"));

        using var otherContext = await session.Browser.GetApiAsync($"/api/{BffFactory.ContextName}/cases");
        otherContext.StatusCode.ShouldBe(HttpStatusCode.OK, "a failing context does not take the others down");
    }
}

/// <summary>Chaos can never be switched on outside Testing and Development, and is off unless asked for (#92).</summary>
public sealed class ChaosGuardTests
{
    [Fact]
    public async Task ChaosEnabledInProduction_StopsTheBffFromStarting()
    {
        await using var provider = await FakeOidcProvider.StartAsync();
        await using var echo = await EchoApi.StartAsync();
        await using var factory = new BffFactory(provider, echo, new Dictionary<string, string?> { ["Chaos:Enabled"] = "true" });

        var failure = Should.Throw<InvalidOperationException>(() => factory.Server);
        failure.Message.ShouldContain("Chaos:Enabled is true in the 'Production' environment");
    }

    [Theory]
    [InlineData("Testing")]
    [InlineData("Production")]
    public async Task WithoutChaosEnabled_TheForwarderHasNoChaosHandler(string environment)
    {
        await using var provider = await FakeOidcProvider.StartAsync();
        await using var echo = await EchoApi.StartAsync();
        await using var factory = new BffFactory(provider, echo, environment: environment);

        factory.Services.GetRequiredService<IForwarderHttpClientFactory>().ShouldNotBeOfType<ChaosForwarderHttpClientFactory>();
        factory.Services.GetRequiredService<IHostEnvironment>().EnvironmentName.ShouldBe(environment);
    }
}
