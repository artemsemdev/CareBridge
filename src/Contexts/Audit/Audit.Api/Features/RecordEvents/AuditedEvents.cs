using System.Reflection;
using CareBridge.BuildingBlocks.Contracts;
using CareBridge.BuildingBlocks.Messaging;
using Wolverine;

namespace Audit.Api.Features.RecordEvents;

/// <summary>
/// Every integration event the audit context consumes: all of them (ADR-014, event-contract-policy.md section 7), and
/// the access events of its own contract that the BFF publishes (<c>Audit.Contracts.PatientRecordAccessed</c>, #85). The
/// list is not written by hand: it is every <see cref="IIntegrationEvent"/> in the Contracts assemblies, so a new event of
/// a known context is subscribed to and audited without a change here, and a new context's Contracts assembly is one
/// line in <see cref="ContractAssemblies"/> (the tests fail until it is there).
/// </summary>
internal static class AuditedEvents
{
    /// <summary>
    /// The Contracts assemblies whose events are audited: every context's, audit's own included (the access events).
    /// </summary>
    public static IReadOnlyList<Assembly> ContractAssemblies { get; } =
    [
        typeof(Audit.Contracts.PatientRecordAccessed).Assembly,
        typeof(CareManagement.Contracts.CaseOpened).Assembly,
        typeof(Coordination.Contracts.TaskCreated).Assembly,
        typeof(Insights.Contracts.InsightsSubscription).Assembly,   // no events today: insights publishes nothing (#86)
        typeof(Monitoring.Contracts.AlertRaised).Assembly,
        typeof(Notifications.Contracts.NotificationSent).Assembly,
    ];

    /// <summary>Gets the audited event types, ordered by their versioned message type name.</summary>
    public static IReadOnlyList<Type> Types { get; } =
    [
        .. ContractAssemblies
            .SelectMany(assembly => assembly.GetExportedTypes())
            .Where(type => typeof(IIntegrationEvent).IsAssignableFrom(type) && IntegrationEventDescriptor.TryCreate(type, out _, out _))
            .OrderBy(type => IntegrationEventDescriptor.For(type).MessageTypeName, StringComparer.Ordinal),
    ];

    private static readonly MethodInfo SubscribeMethod =
        typeof(CareBridgeMessagingBuilder).GetMethod(nameof(CareBridgeMessagingBuilder.Subscribe))
        ?? throw new InvalidOperationException($"{nameof(CareBridgeMessagingBuilder)}.{nameof(CareBridgeMessagingBuilder.Subscribe)} was not found.");

    /// <summary>
    /// Subscribes the context to every audited event (the audit subscription of each topic, declared in the AppHost) and
    /// routes them all to the one generic handler, <see cref="AuditEventsHandler"/>.
    /// </summary>
    /// <param name="messaging">The context's messaging declaration.</param>
    /// <returns>The same declaration.</returns>
    public static CareBridgeMessagingBuilder SubscribeToAll(this CareBridgeMessagingBuilder messaging)
    {
        ArgumentNullException.ThrowIfNull(messaging);

        foreach (var type in Types)
        {
            SubscribeMethod.MakeGenericMethod(type).Invoke(messaging, null);
        }

        // Wolverine finds a handler per concrete message type; every audited event goes to the handler of the interface.
        return messaging.ConfigureWolverine(wolverine => wolverine.Policies.ForwardHandledTypes(new IntegrationEventForwarding()));
    }

    /// <summary>Forwards each concrete integration event to the handler of <see cref="IIntegrationEvent"/>.</summary>
    private sealed class IntegrationEventForwarding : IHandledTypeRule
    {
        public bool TryFindHandledType(Type concreteType, out Type handlerType)
        {
            if (typeof(IIntegrationEvent).IsAssignableFrom(concreteType) && concreteType != typeof(IIntegrationEvent))
            {
                handlerType = typeof(IIntegrationEvent);
                return true;
            }

            handlerType = concreteType;
            return false;
        }
    }
}
