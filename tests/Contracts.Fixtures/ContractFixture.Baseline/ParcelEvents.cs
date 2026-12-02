using CareBridge.BuildingBlocks.Contracts;

namespace ContractFixture.Baseline;

// The committed version of each fixture event. ContractFixture.Current changes them; the self-tests export these
// schemas as the baseline and check the current ones against it.

[IntegrationEvent("carebridge.fixture.field-removed", version: 1)]
public sealed record ParcelDispatched(Guid ParcelId, string RouteCode, DateTimeOffset DispatchedAt) : IIntegrationEvent;

[IntegrationEvent("carebridge.fixture.field-renamed", version: 1)]
public sealed record ParcelDelivered(Guid ParcelId, DateTimeOffset DeliveredAt) : IIntegrationEvent;

[IntegrationEvent("carebridge.fixture.type-changed", version: 1)]
public sealed record ParcelWeighed(Guid ParcelId, int WeightGrams, Guid DepotId) : IIntegrationEvent;

[IntegrationEvent("carebridge.fixture.required-field-added", version: 1)]
public sealed record ParcelReturned(Guid ParcelId, DateTimeOffset ReturnedAt) : IIntegrationEvent;

[IntegrationEvent("carebridge.fixture.optional-field-added", version: 1)]
public sealed record ParcelScanned(Guid ParcelId, DateTimeOffset ScannedAt) : IIntegrationEvent;

[IntegrationEvent("carebridge.fixture.made-optional", version: 1)]
public sealed record ParcelHeld(Guid ParcelId, Guid HoldId) : IIntegrationEvent;

[IntegrationEvent("carebridge.fixture.enum-value-removed", version: 1)]
public sealed record ParcelStatusChanged(Guid ParcelId, ParcelStatus Status) : IIntegrationEvent;

public enum ParcelStatus
{
    Created,
    InTransit,
    Lost,
}

[IntegrationEvent("carebridge.fixture.enum-value-added", version: 1)]
public sealed record ParcelPrioritized(Guid ParcelId, ParcelPriority Priority) : IIntegrationEvent;

public enum ParcelPriority
{
    Low,
    High,
}

[IntegrationEvent("carebridge.fixture.nested-field-removed", version: 1)]
public sealed record RouteAssigned(Guid RouteId, IReadOnlyList<RouteStop> Stops) : IIntegrationEvent;

public sealed record RouteStop(Guid StopId, int Sequence);

[IntegrationEvent("carebridge.fixture.version-bumped", version: 1)]
public sealed record ParcelLabelled(Guid ParcelId, string LabelCode) : IIntegrationEvent;

[IntegrationEvent("carebridge.fixture.unchanged", version: 1)]
public sealed record CourierAssigned(Guid ParcelId, Guid CourierId, DateTimeOffset AssignedAt) : IIntegrationEvent;
