using System.Reflection;
using CareBridge.BuildingBlocks.Contracts;
using Wolverine;

namespace CareBridge.BuildingBlocks.Messaging;

/// <summary>
/// Declares what a bounded context publishes and consumes. Passed to
/// <see cref="CareBridgeMessagingExtensions.AddCareBridgeMessaging{TDbContext}"/>:
/// <code>
/// builder.AddCareBridgeMessaging&lt;MonitoringDbContext&gt;("monitoring", "monitoring-db", messaging => messaging
///     .Publish&lt;AlertRaised&gt;()
///     .Subscribe&lt;CaseOpened&gt;());
/// </code>
/// </summary>
public sealed class CareBridgeMessagingBuilder
{
    private readonly List<Type> _published = [];
    private readonly List<Type> _subscribed = [];
    private readonly List<Action<WolverineOptions>> _wolverine = [];

    internal CareBridgeMessagingBuilder(string contextName, Assembly handlerAssembly)
    {
        ContextName = contextName;
        HandlerAssembly = handlerAssembly;
    }

    /// <summary>Gets the name of the bounded context, which is also its subscription name.</summary>
    public string ContextName { get; }

    /// <summary>Gets the assembly that Wolverine scans for handlers.</summary>
    public Assembly HandlerAssembly { get; private set; }

    /// <summary>Gets the event types the context publishes.</summary>
    public IReadOnlyList<Type> Published => _published;

    /// <summary>Gets the event types the context consumes.</summary>
    public IReadOnlyList<Type> Subscribed => _subscribed;

    internal IReadOnlyList<Action<WolverineOptions>> WolverineCustomizations => _wolverine;

    /// <summary>
    /// Publishes <typeparamref name="TEvent"/> to its topic (<see cref="MessagingTopology.TopicFor{TEvent}"/>) through the
    /// durable outbox.
    /// </summary>
    /// <typeparam name="TEvent">The integration event type.</typeparam>
    /// <returns>The same builder, for chaining.</returns>
    public CareBridgeMessagingBuilder Publish<TEvent>()
        where TEvent : class, IIntegrationEvent
    {
        Add(_published, typeof(TEvent));
        return this;
    }

    /// <summary>
    /// Consumes <typeparamref name="TEvent"/> from the context's subscription of the event's topic, through the durable
    /// inbox. The context also needs a handler: a class with a <c>Handle(TEvent, ...)</c> method in
    /// <see cref="HandlerAssembly"/>.
    /// </summary>
    /// <typeparam name="TEvent">The integration event type.</typeparam>
    /// <returns>The same builder, for chaining.</returns>
    public CareBridgeMessagingBuilder Subscribe<TEvent>()
        where TEvent : class, IIntegrationEvent
    {
        Add(_subscribed, typeof(TEvent));
        return this;
    }

    /// <summary>
    /// Sets the assembly Wolverine scans for handlers. Defaults to the assembly of the context's <c>DbContext</c>.
    /// </summary>
    /// <param name="assembly">The assembly.</param>
    /// <returns>The same builder, for chaining.</returns>
    public CareBridgeMessagingBuilder DiscoverHandlersIn(Assembly assembly)
    {
        ArgumentNullException.ThrowIfNull(assembly);
        HandlerAssembly = assembly;
        return this;
    }

    /// <summary>
    /// Changes the Wolverine options after the building block has applied its own. An escape hatch for what the block
    /// does not cover yet; prefer extending the block so that every context stays configured the same way.
    /// </summary>
    /// <param name="configure">The change.</param>
    /// <returns>The same builder, for chaining.</returns>
    public CareBridgeMessagingBuilder ConfigureWolverine(Action<WolverineOptions> configure)
    {
        ArgumentNullException.ThrowIfNull(configure);
        _wolverine.Add(configure);
        return this;
    }

    private static void Add(List<Type> types, Type eventType)
    {
        // Validates the [IntegrationEvent] identity up front, so a missing attribute fails at start-up.
        _ = IntegrationEventDescriptor.For(eventType);
        if (!types.Contains(eventType))
        {
            types.Add(eventType);
        }
    }
}
