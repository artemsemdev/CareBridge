using System.Collections.Frozen;
using System.Text.Json;
using CareBridge.BuildingBlocks.Contracts;
using CareBridge.BuildingBlocks.Messaging;
using Cm = CareManagement.Contracts;
using Co = Coordination.Contracts;
using Mo = Monitoring.Contracts;
using No = Notifications.Contracts;

namespace Insights.Api.Infrastructure.Projections;

/// <summary>
/// The integration events insights consumes: every event the other contexts publish. The messaging registration
/// subscribes to each (<c>Subscribe&lt;T&gt;()</c>), the AppHost declares an <c>insights</c> subscription on each topic,
/// and the event archive stores each in its wire format, from which a rebuild reads it back.
/// </summary>
internal static class ConsumedEvents
{
    /// <summary>Gets the consumed contract types, by producing context.</summary>
    public static IReadOnlyList<Type> Types { get; } =
    [
        typeof(Cm.CaseOpened),
        typeof(Cm.CaseStatusChanged),
        typeof(Cm.CarePlanActivated),
        typeof(Cm.MilestoneCompleted),
        typeof(Cm.MilestoneSkipped),
        typeof(Cm.MilestoneMissed),
        typeof(Mo.ObservationRecorded),
        typeof(Mo.AlertRaised),
        typeof(Mo.AlertAcknowledged),
        typeof(Mo.AlertResolved),
        typeof(Mo.AlertEscalated),
        typeof(Co.TaskCreated),
        typeof(Co.TaskAssigned),
        typeof(Co.TaskStatusChanged),
        typeof(Co.TaskCompleted),
        typeof(Co.AppointmentBooked),
        typeof(Co.AppointmentStatusChanged),
        typeof(Co.AppointmentCompleted),
        typeof(Co.AppointmentMissed),
        typeof(No.NotificationSent),
    ];

    private static readonly FrozenDictionary<(string Type, int Version), Type> ByName = Types
        .Select(IntegrationEventDescriptor.For)
        .ToFrozenDictionary(descriptor => (descriptor.Type, descriptor.Version), descriptor => descriptor.ClrType);

    /// <summary>Serializes an event in the contract's wire format, as the producer sent it.</summary>
    /// <param name="integrationEvent">The event.</param>
    /// <returns>The JSON.</returns>
    public static string Serialize(object integrationEvent)
    {
        ArgumentNullException.ThrowIfNull(integrationEvent);

        return JsonSerializer.Serialize(integrationEvent, integrationEvent.GetType(), IntegrationEventJson.Options);
    }

    /// <summary>Reads an archived event back.</summary>
    /// <param name="type">Its type, for example <c>carebridge.monitoring.alert-raised</c>.</param>
    /// <param name="version">Its version.</param>
    /// <param name="payload">Its JSON.</param>
    /// <returns>The contract instance.</returns>
    /// <exception cref="NonTransientMessageException">The type and version are not consumed here.</exception>
    public static object Deserialize(string type, int version, string payload)
    {
        if (!ByName.TryGetValue((type, version), out var clrType))
        {
            throw new NonTransientMessageException($"The archived event type {type} v{version} is not consumed by insights.");
        }

        return JsonSerializer.Deserialize(payload, clrType, IntegrationEventJson.Options)
            ?? throw new NonTransientMessageException($"The archived {type} v{version} event is empty.");
    }
}
