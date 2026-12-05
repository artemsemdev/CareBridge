using System.Globalization;
using System.Net;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using Polly;
using Polly.Simmy;
using Polly.Simmy.Fault;
using Polly.Simmy.Latency;
using Polly.Simmy.Outcomes;

namespace CareBridge.ServiceDefaults.Chaos;

/// <summary>
/// The chaos strategies of <see cref="CareBridgeChaosOptions"/> (#92): the guard that keeps them out of production and
/// the Polly v8 pipeline that injects the faults. <c>AddServiceDefaults</c> puts them on every <c>HttpClient</c> from
/// <c>IHttpClientFactory</c>; the BFF also puts them on its YARP forwarder.
/// </summary>
public static class CareBridgeChaos
{
    /// <summary>
    /// Decides whether the chaos strategies are registered: only when <c>Chaos:Enabled</c> is <see langword="true"/> and
    /// the environment is one of <see cref="CareBridgeChaosOptions.AllowedEnvironments"/>.
    /// </summary>
    /// <param name="configuration">The host's configuration.</param>
    /// <param name="environment">The host's environment.</param>
    /// <returns><see langword="true"/> when chaos is on; <see langword="false"/> otherwise.</returns>
    /// <exception cref="InvalidOperationException">
    /// Chaos is enabled in an environment that does not allow it (Production, Staging, ...), or a setting is out of range.
    /// The host does not start, so chaos can never reach production by a stray setting.
    /// </exception>
    public static bool IsActive(IConfiguration configuration, IHostEnvironment environment)
    {
        ArgumentNullException.ThrowIfNull(configuration);
        ArgumentNullException.ThrowIfNull(environment);

        var options = Read(configuration);
        if (!options.Enabled)
        {
            return false;
        }

        if (!CareBridgeChaosOptions.AllowedEnvironments.Contains(environment.EnvironmentName, StringComparer.OrdinalIgnoreCase))
        {
            throw new InvalidOperationException(
                $"{CareBridgeChaosOptions.SectionName}:Enabled is true in the '{environment.EnvironmentName}' environment. Fault injection "
                + $"is for resilience tests only and is allowed in {string.Join(" and ", CareBridgeChaosOptions.AllowedEnvironments)}; "
                + "remove the setting. The service does not start with it.");
        }

        Validate(options);
        return true;
    }

    /// <summary>
    /// Adds the three chaos strategies (latency, then an exception, then an HTTP error response) to a pipeline. Each call
    /// reads the current <see cref="CareBridgeChaosOptions"/>, so changing them takes effect at once.
    /// </summary>
    /// <param name="builder">The pipeline builder; the strategies belong innermost, after any retry or circuit breaker.</param>
    /// <param name="options">The options.</param>
    /// <returns>The same builder.</returns>
    public static ResiliencePipelineBuilder<HttpResponseMessage> AddCareBridgeChaos(
        this ResiliencePipelineBuilder<HttpResponseMessage> builder,
        IOptionsMonitor<CareBridgeChaosOptions> options)
    {
        ArgumentNullException.ThrowIfNull(builder);
        ArgumentNullException.ThrowIfNull(options);

        return builder
            .AddChaosLatency(new ChaosLatencyStrategyOptions
            {
                Name = "carebridge-chaos-latency",
                EnabledGenerator = _ => ValueTask.FromResult(options.CurrentValue.Enabled),
                InjectionRateGenerator = _ => ValueTask.FromResult(options.CurrentValue.LatencyInjectionRate),
                LatencyGenerator = _ => ValueTask.FromResult(options.CurrentValue.Latency),
            })
            .AddChaosFault(new ChaosFaultStrategyOptions
            {
                Name = "carebridge-chaos-fault",
                EnabledGenerator = _ => ValueTask.FromResult(options.CurrentValue.Enabled),
                InjectionRateGenerator = _ => ValueTask.FromResult(options.CurrentValue.FaultInjectionRate),
                FaultGenerator = _ => ValueTask.FromResult<Exception?>(new HttpRequestException("Chaos: an injected connection failure (Chaos:FaultInjectionRate).")),
            })
            .AddChaosOutcome(new ChaosOutcomeStrategyOptions<HttpResponseMessage>
            {
                Name = "carebridge-chaos-outcome",
                EnabledGenerator = _ => ValueTask.FromResult(options.CurrentValue.Enabled),
                InjectionRateGenerator = _ => ValueTask.FromResult(options.CurrentValue.OutcomeInjectionRate),
                OutcomeGenerator = _ => ValueTask.FromResult<Outcome<HttpResponseMessage>?>(
                    Outcome.FromResult(new HttpResponseMessage((HttpStatusCode)options.CurrentValue.OutcomeStatusCode))),
            });
    }

    internal static CareBridgeChaosOptions Read(IConfiguration configuration) =>
        configuration.GetSection(CareBridgeChaosOptions.SectionName).Get<CareBridgeChaosOptions>() ?? new CareBridgeChaosOptions();

    private static void Validate(CareBridgeChaosOptions options)
    {
        CheckRate(options.LatencyInjectionRate, nameof(CareBridgeChaosOptions.LatencyInjectionRate));
        CheckRate(options.FaultInjectionRate, nameof(CareBridgeChaosOptions.FaultInjectionRate));
        CheckRate(options.OutcomeInjectionRate, nameof(CareBridgeChaosOptions.OutcomeInjectionRate));
        if (options.Latency < TimeSpan.Zero)
        {
            throw new InvalidOperationException($"{CareBridgeChaosOptions.SectionName}:Latency must not be negative.");
        }

        if (options.OutcomeStatusCode is < 100 or > 599)
        {
            throw new InvalidOperationException($"{CareBridgeChaosOptions.SectionName}:OutcomeStatusCode must be an HTTP status code.");
        }
    }

    private static void CheckRate(double rate, string name)
    {
        if (rate is < 0 or > 1 || double.IsNaN(rate))
        {
            throw new InvalidOperationException(string.Create(
                CultureInfo.InvariantCulture,
                $"{CareBridgeChaosOptions.SectionName}:{name} must be between 0 and 1; it is {rate}."));
        }
    }
}

/// <summary>Logs a warning at start-up while chaos is on, so a log reader never mistakes injected faults for real ones.</summary>
/// <param name="options">The options.</param>
/// <param name="environment">The environment.</param>
/// <param name="logger">The logger.</param>
internal sealed partial class ChaosStartupWarning(
    IOptionsMonitor<CareBridgeChaosOptions> options,
    IHostEnvironment environment,
    ILogger<ChaosStartupWarning> logger) : IHostedService
{
    public Task StartAsync(CancellationToken cancellationToken)
    {
        var current = options.CurrentValue;
        LogChaosOn(environment.EnvironmentName, current.LatencyInjectionRate, current.Latency, current.FaultInjectionRate, current.OutcomeInjectionRate, current.OutcomeStatusCode);
        return Task.CompletedTask;
    }

    public Task StopAsync(CancellationToken cancellationToken) => Task.CompletedTask;

    [LoggerMessage(
        Level = LogLevel.Warning,
        Message = "Chaos is ON ({Environment}): outgoing HTTP calls get latency at rate {LatencyRate} ({Latency}), faults at rate "
            + "{FaultRate} and HTTP {StatusCode} at rate {OutcomeRate}. Turn it off with Chaos__Enabled=false.")]
    private partial void LogChaosOn(string environment, double latencyRate, TimeSpan latency, double faultRate, double outcomeRate, int statusCode);
}
