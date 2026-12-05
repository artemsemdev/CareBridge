using System.Collections.Concurrent;
using System.Globalization;
using CareBridge.Bff.Configuration;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.Options;
using Microsoft.Net.Http.Headers;
using Polly;
using Polly.CircuitBreaker;
using Yarp.ReverseProxy.Forwarder;
using Yarp.ReverseProxy.Model;

namespace CareBridge.Bff.Proxy;

/// <summary>
/// Runs in the YARP pipeline of a context route, around the forwarding (#92). It gives the browser a fast, well-formed
/// answer when a context API is slow or down, instead of a hanging request or an empty <c>502</c>:
/// <list type="bullet">
/// <item><description>
/// <b>Circuit breaker per context</b> (<see cref="ContextCircuitBreakers"/>): while it is open the request is not
/// forwarded; the browser gets <c>503</c> ProblemDetails with <c>Retry-After</c> at once.
/// </description></item>
/// <item><description>
/// <b>Forwarding errors as ProblemDetails</b>: no response within <c>Bff:Resilience:Timeout</c> is <c>504</c>; a context
/// that cannot be reached is <c>502</c>. Both carry the trace id, like every BFF problem.
/// </description></item>
/// </list>
/// A response the context sent, a <c>5xx</c> included, passes through unchanged; a <c>5xx</c> or <c>408</c> counts as a
/// failure for the breaker. A browser that gave up (a cancelled request) counts as nothing.
/// </summary>
internal sealed class ContextCircuitBreakerMiddleware(RequestDelegate next, ContextCircuitBreakers breakers)
{
    public async Task InvokeAsync(HttpContext context)
    {
        var proxy = context.GetReverseProxyFeature();
        var route = proxy.Route.Config;
        if (route.Metadata is null || !route.Metadata.TryGetValue(ProxyRoutes.ContextMetadata, out var contextName))
        {
            await next(context).ConfigureAwait(false);
            return;
        }

        var circuit = breakers.For(contextName);
        try
        {
            await circuit.Pipeline.ExecuteAsync(
                static async (state, _) =>
                {
                    await state.Next(state.Context).ConfigureAwait(false);
                    return ContextCallOutcome.Succeeded(state.Context);
                },
                (Next: next, Context: context),
                context.RequestAborted).ConfigureAwait(false);
        }
        catch (BrokenCircuitException)
        {
            var retryAfter = circuit.RetryAfter();
            context.Response.Headers[HeaderNames.RetryAfter] = ((int)Math.Ceiling(retryAfter.TotalSeconds)).ToString(CultureInfo.InvariantCulture);
            await BffProblems.WriteAsync(
                context,
                StatusCodes.Status503ServiceUnavailable,
                "Service temporarily unavailable",
                $"The {contextName} service is not responding, so the request was not sent. Try again in a few seconds.").ConfigureAwait(false);
            return;
        }

        if (context.Features.Get<IForwarderErrorFeature>() is { } error && ContextCallOutcome.IsContextFailure(error.Error))
        {
            var timedOut = error.Error == ForwarderError.RequestTimedOut;
            await BffProblems.WriteAsync(
                context,
                timedOut ? StatusCodes.Status504GatewayTimeout : StatusCodes.Status502BadGateway,
                timedOut ? "Service timed out" : "Service unreachable",
                timedOut
                    ? $"The {contextName} service did not answer in time. Try again later."
                    : $"The {contextName} service could not be reached. Try again later.").ConfigureAwait(false);
        }
    }
}

/// <summary>Classifies a forwarded call for the circuit breaker.</summary>
internal static class ContextCallOutcome
{
    /// <summary>Returns whether the context answered usefully: no forwarding error on its side, and neither 5xx nor 408.</summary>
    /// <param name="context">The request, after forwarding.</param>
    /// <returns><see langword="false"/> for a failure of the context.</returns>
    public static bool Succeeded(HttpContext context)
    {
        if (context.Features.Get<IForwarderErrorFeature>() is { } error)
        {
            return !IsContextFailure(error.Error);
        }

        return context.Response.StatusCode is < StatusCodes.Status500InternalServerError and not StatusCodes.Status408RequestTimeout;
    }

    /// <summary>Returns whether a forwarding error is the context's (or the network's) fault rather than the browser's.</summary>
    /// <param name="error">The error.</param>
    /// <returns><see langword="true"/> for no connection, a timeout, a broken response or no destination.</returns>
    public static bool IsContextFailure(ForwarderError error) => error is ForwarderError.Request
        or ForwarderError.RequestTimedOut
        or ForwarderError.RequestBodyDestination
        or ForwarderError.ResponseHeaders
        or ForwarderError.ResponseBodyDestination
        or ForwarderError.UpgradeRequestDestination
        or ForwarderError.UpgradeResponseDestination
        or ForwarderError.NoAvailableDestinations;
}

/// <summary>
/// One Polly circuit breaker per context (<see cref="BffResilienceOptions"/>), shared by every request and every user:
/// a context that is down is down for everyone.
/// </summary>
internal sealed partial class ContextCircuitBreakers(
    IOptions<BffOptions> options,
    TimeProvider clock,
    ILogger<ContextCircuitBreakers> logger)
{
    private readonly ConcurrentDictionary<string, ContextCircuit> _circuits = new(StringComparer.Ordinal);

    /// <summary>Gets the circuit of a context.</summary>
    /// <param name="contextName">The context name, for example <c>care-management</c>.</param>
    /// <returns>The circuit.</returns>
    public ContextCircuit For(string contextName) => _circuits.GetOrAdd(contextName, Create);

    private ContextCircuit Create(string contextName)
    {
        var settings = options.Value.Resilience;
        var circuit = new ContextCircuit(clock, settings.BreakDuration);
        circuit.Pipeline = new ResiliencePipelineBuilder<bool> { Name = $"bff-context-{contextName}", TimeProvider = clock }
            .AddCircuitBreaker(new CircuitBreakerStrategyOptions<bool>
            {
                FailureRatio = settings.FailureRatio,
                MinimumThroughput = settings.MinimumThroughput,
                SamplingDuration = settings.SamplingDuration,
                BreakDuration = settings.BreakDuration,
                StateProvider = circuit.State,
                ShouldHandle = arguments => ValueTask.FromResult(arguments.Outcome switch
                {
                    // The browser gave up: not the context's fault.
                    { Exception: OperationCanceledException } => !arguments.Context.CancellationToken.IsCancellationRequested,
                    { Exception: not null } => true,
                    { Result: var succeeded } => !succeeded,
                }),
                OnOpened = arguments =>
                {
                    circuit.Opened(arguments.BreakDuration);
                    LogOpened(contextName, arguments.BreakDuration);
                    return ValueTask.CompletedTask;
                },
                OnHalfOpened = _ =>
                {
                    LogHalfOpened(contextName);
                    return ValueTask.CompletedTask;
                },
                OnClosed = _ =>
                {
                    LogClosed(contextName);
                    return ValueTask.CompletedTask;
                },
            })
            .Build();
        return circuit;
    }

    [LoggerMessage(Level = LogLevel.Warning, Message = "The {Context} context is failing: its circuit is open for {BreakDuration}; the BFF answers 503 without calling it.")]
    private partial void LogOpened(string context, TimeSpan breakDuration);

    [LoggerMessage(Level = LogLevel.Information, Message = "The {Context} context's circuit is half-open: the next request is a trial call.")]
    private partial void LogHalfOpened(string context);

    [LoggerMessage(Level = LogLevel.Information, Message = "The {Context} context answers again: its circuit is closed.")]
    private partial void LogClosed(string context);
}

/// <summary>The circuit breaker of one context.</summary>
/// <param name="clock">The clock.</param>
/// <param name="breakDuration">The configured break, the fallback for <see cref="RetryAfter"/>.</param>
internal sealed class ContextCircuit(TimeProvider clock, TimeSpan breakDuration)
{
    private long _openUntilTicks;

    /// <summary>Gets the pipeline that runs a forwarded call through the breaker.</summary>
    public ResiliencePipeline<bool> Pipeline { get; set; } = ResiliencePipeline<bool>.Empty;

    /// <summary>Gets the breaker's state, for diagnostics and tests.</summary>
    public CircuitBreakerStateProvider State { get; } = new();

    /// <summary>Records that the circuit opened.</summary>
    /// <param name="duration">For how long.</param>
    public void Opened(TimeSpan duration) => Interlocked.Exchange(ref _openUntilTicks, (clock.GetUtcNow() + duration).UtcTicks);

    /// <summary>Returns how long until the circuit lets a trial call through: at least one second.</summary>
    /// <returns>The time to wait.</returns>
    public TimeSpan RetryAfter()
    {
        var openUntil = Interlocked.Read(ref _openUntilTicks);
        var remaining = openUntil == 0 ? breakDuration : new DateTimeOffset(openUntil, TimeSpan.Zero) - clock.GetUtcNow();
        return remaining < TimeSpan.FromSeconds(1) ? TimeSpan.FromSeconds(1) : remaining;
    }
}
