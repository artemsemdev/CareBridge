using System.Reflection;
using CareBridge.BuildingBlocks.Contracts;
using Wolverine.Util;

namespace CareBridge.BuildingBlocks.Messaging;

/// <summary>
/// Names every integration event on the wire by its versioned message type name, <c>&lt;type&gt;.v&lt;version&gt;</c> from
/// <c>[IntegrationEvent]</c>, instead of the CLR type name Wolverine uses by default (ADR-016 risk 7). Renaming or
/// moving the C# type then never changes the wire contract.
/// </summary>
/// <remarks>
/// <c>WolverineOptions.RegisterMessageType(type, alias)</c> only teaches Wolverine to <em>read</em> an alias; outgoing
/// envelopes keep the CLR name (verified against Wolverine 6.67). This strategy runs first in Wolverine's process-wide
/// naming chain, so it applies to sending and receiving alike. Wolverine attributes such as <c>[MessageIdentity]</c>
/// would do the same, but Contracts projects stay free of infrastructure references.
/// </remarks>
internal sealed class IntegrationEventMessageNaming : IMessageTypeNaming
{
    /// <inheritdoc />
    public bool TryDetermineName(Type messageType, out string messageTypeName)
    {
        ArgumentNullException.ThrowIfNull(messageType);

        if (typeof(IIntegrationEvent).IsAssignableFrom(messageType) && messageType.GetCustomAttribute<IntegrationEventAttribute>(inherit: false) is not null)
        {
            messageTypeName = IntegrationEventDescriptor.For(messageType).MessageTypeName;
            return true;
        }

        messageTypeName = null!;
        return false;
    }
}
