namespace CareBridge.ServiceDefaults.Chaos;

/// <summary>
/// Fault injection for resilience tests (#92, ADR-019 layer 15), bound from the <see cref="SectionName"/> section: Polly
/// chaos strategies (latency, an exception, an HTTP error response) on the outgoing HTTP calls of a service. Off by
/// default. It can only be turned on in the <see cref="AllowedEnvironments"/>: a service in any other environment, such
/// as Production, refuses to start when <see cref="Enabled"/> is <see langword="true"/> (<see cref="CareBridgeChaos.IsActive"/>).
/// </summary>
/// <remarks>
/// <para>
/// The strategies are registered at start-up only when the environment allows chaos and <see cref="Enabled"/> is
/// <see langword="true"/>. While they are registered, every value is read again on each call
/// (<c>IOptionsMonitor</c>), so a test or an operator of the local stack can change the rates or switch chaos off without
/// a restart; nothing can switch it on in a service that started without it.
/// </para>
/// <para>
/// Example, the BFF of a local stack whose context calls take 3 seconds each:
/// <c>DOTNET_ENVIRONMENT=Development Chaos__Enabled=true Chaos__LatencyInjectionRate=1 Chaos__Latency=00:00:03</c>.
/// </para>
/// </remarks>
public sealed class CareBridgeChaosOptions
{
    /// <summary>The configuration section.</summary>
    public const string SectionName = "Chaos";

    /// <summary>The environment the resilience tests run the hosts in.</summary>
    public const string TestingEnvironment = "Testing";

    /// <summary>Gets the environments in which chaos may be enabled: Testing and Development (the local stack).</summary>
    public static IReadOnlyList<string> AllowedEnvironments { get; } = [TestingEnvironment, "Development"];

    /// <summary>Gets or sets a value indicating whether faults are injected. Off by default.</summary>
    public bool Enabled { get; set; }

    /// <summary>Gets or sets the share of calls (0 to 1) delayed by <see cref="Latency"/>.</summary>
    public double LatencyInjectionRate { get; set; }

    /// <summary>Gets or sets the delay added to a call chosen by <see cref="LatencyInjectionRate"/>. Default 2 seconds.</summary>
    public TimeSpan Latency { get; set; } = TimeSpan.FromSeconds(2);

    /// <summary>
    /// Gets or sets the share of calls (0 to 1) that fail with an <see cref="HttpRequestException"/> before they reach the
    /// network, as a refused connection does.
    /// </summary>
    public double FaultInjectionRate { get; set; }

    /// <summary>Gets or sets the share of calls (0 to 1) answered with <see cref="OutcomeStatusCode"/> without being sent.</summary>
    public double OutcomeInjectionRate { get; set; }

    /// <summary>Gets or sets the status code of an injected response. Default 503 Service Unavailable.</summary>
    public int OutcomeStatusCode { get; set; } = 503;
}
