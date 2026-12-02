using JasperFx.CodeGeneration;
using Wolverine;

namespace CareBridge.BuildingBlocks.Messaging;

/// <summary>
/// Settings of the messaging building block, bound from the <see cref="SectionName"/> configuration section
/// (appsettings, environment variables such as <c>Messaging__Durability=Solo</c>, or the AppHost).
/// </summary>
public sealed class CareBridgeMessagingOptions
{
    /// <summary>The configuration section the options are bound from.</summary>
    public const string SectionName = "Messaging";

    /// <summary>The default connection name of the Service Bus namespace: the AppHost resource name.</summary>
    public const string DefaultBrokerConnectionName = "messaging";

    /// <summary>The default PostgreSQL schema of Wolverine's envelope tables.</summary>
    public const string DefaultSchema = "wolverine";

    /// <summary>Gets or sets the connection name of the Service Bus namespace (<c>ConnectionStrings:{name}</c>).</summary>
    public string BrokerConnectionName { get; set; } = DefaultBrokerConnectionName;

    /// <summary>
    /// Gets or sets the PostgreSQL schema of Wolverine's outbox, inbox, scheduled-message, node and dead-letter tables in
    /// the context's own database.
    /// </summary>
    public string Schema { get; set; } = DefaultSchema;

    /// <summary>
    /// Gets or sets the durability mode. <see cref="DurabilityMode.Balanced"/> (the default) spreads the durability
    /// agents over the replicas of a context, as in Azure; <see cref="DurabilityMode.Solo"/> runs them all on one node,
    /// which restarts faster in tests.
    /// </summary>
    public DurabilityMode Durability { get; set; } = DurabilityMode.Balanced;

    /// <summary>
    /// Gets or sets the back-off before each retry of a transient handler failure. The first attempt plus one retry per
    /// delay is the total number of attempts; then the message is dead-lettered. The default, 200 ms and 1 s, gives
    /// three attempts with an exponential gap (ADR-016 §3). Retries run in-process and never re-publish to the topic.
    /// Configured values replace the default list (<c>Messaging__RetryDelays__0=00:00:00.250</c>, ...).
    /// </summary>
    public IReadOnlyList<TimeSpan> RetryDelays { get; set; } = [TimeSpan.FromMilliseconds(200), TimeSpan.FromSeconds(1)];

    /// <summary>
    /// Gets or sets how long the inbox keeps the ids of handled messages to discard redeliveries. The default is 24 hours.
    /// </summary>
    public TimeSpan InboxRetention { get; set; } = TimeSpan.FromHours(24);

    /// <summary>
    /// Gets or sets how often the dead-letter monitor counts dead letters (the Wolverine table and the native Service Bus
    /// dead-letter queues of the context's subscriptions). The default is 30 seconds.
    /// </summary>
    public TimeSpan DeadLetterPollInterval { get; set; } = TimeSpan.FromSeconds(30);

    /// <summary>
    /// Gets or sets how Wolverine loads handler code. <see cref="TypeLoadMode.Dynamic"/> (the default) generates and
    /// compiles it at start-up and needs a reference to <c>WolverineFx.RuntimeCompilation</c> in the host;
    /// <see cref="TypeLoadMode.Static"/> loads code pre-generated with <c>dotnet run -- codegen write</c>, for fast cold
    /// starts in Azure Container Apps (docs/developer/messaging.md, "Code generation").
    /// </summary>
    public TypeLoadMode CodeGeneration { get; set; } = TypeLoadMode.Dynamic;

    /// <summary>
    /// Gets or sets the Service Bus client's timeout for a single operation. Lower it in tests that simulate an
    /// unreachable broker. The default is 60 seconds.
    /// </summary>
    public TimeSpan BrokerTryTimeout { get; set; } = TimeSpan.FromSeconds(60);

    /// <summary>Gets or sets how often the Service Bus client retries a failed operation. The default is 3.</summary>
    public int BrokerMaxRetries { get; set; } = 3;

    /// <summary>Gets the number of handler attempts before a transiently failing message is dead-lettered.</summary>
    public int MaxAttempts => RetryDelays.Count + 1;
}
