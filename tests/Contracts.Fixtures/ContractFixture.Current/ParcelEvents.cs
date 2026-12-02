using CareBridge.BuildingBlocks.Contracts;

namespace ContractFixture.Current;

// The current version of each fixture event in ContractFixture.Baseline. The comment on each event says how it
// changed and whether the compatibility check must accept or reject the change.

// Breaking: RouteCode was removed.
[IntegrationEvent("carebridge.fixture.field-removed", version: 1)]
public sealed record ParcelDispatched(Guid ParcelId, DateTimeOffset DispatchedAt) : IIntegrationEvent;

// Breaking: DeliveredAt was renamed to HandedOverAt (a removal plus a new required property).
[IntegrationEvent("carebridge.fixture.field-renamed", version: 1)]
public sealed record ParcelDelivered(Guid ParcelId, DateTimeOffset HandedOverAt) : IIntegrationEvent;

// Breaking: WeightGrams changed from integer to number, and DepotId from a uuid to a plain string.
[IntegrationEvent("carebridge.fixture.type-changed", version: 1)]
public sealed record ParcelWeighed(Guid ParcelId, decimal WeightGrams, string DepotId) : IIntegrationEvent;

// Breaking: a new required property.
[IntegrationEvent("carebridge.fixture.required-field-added", version: 1)]
public sealed record ParcelReturned(Guid ParcelId, DateTimeOffset ReturnedAt, Guid ReturnDepotId) : IIntegrationEvent;

// Compatible: a new optional property.
[IntegrationEvent("carebridge.fixture.optional-field-added", version: 1)]
public sealed record ParcelScanned(Guid ParcelId, DateTimeOffset ScannedAt, Guid? ScannerId = null) : IIntegrationEvent;

// Breaking: HoldId became nullable and optional, so consumers can no longer rely on it.
[IntegrationEvent("carebridge.fixture.made-optional", version: 1)]
public sealed record ParcelHeld(Guid ParcelId, Guid? HoldId = null) : IIntegrationEvent;

// Breaking: the enum value Lost was removed.
[IntegrationEvent("carebridge.fixture.enum-value-removed", version: 1)]
public sealed record ParcelStatusChanged(Guid ParcelId, ParcelStatus Status) : IIntegrationEvent;

public enum ParcelStatus
{
    Created,
    InTransit,
}

// Breaking: the enum value Urgent was added; a consumer built against version 1 cannot read it.
[IntegrationEvent("carebridge.fixture.enum-value-added", version: 1)]
public sealed record ParcelPrioritized(Guid ParcelId, ParcelPriority Priority) : IIntegrationEvent;

public enum ParcelPriority
{
    Low,
    High,
    Urgent,
}

// Breaking: Sequence was removed from the nested stop record.
[IntegrationEvent("carebridge.fixture.nested-field-removed", version: 1)]
public sealed record RouteAssigned(Guid RouteId, IReadOnlyList<RouteStop> Stops) : IIntegrationEvent;

public sealed record RouteStop(Guid StopId);

// Compatible: the breaking change is declared as version 2 on a new CLR type. Version 1 is no longer published,
// so its committed schema becomes an orphan.
[IntegrationEvent("carebridge.fixture.version-bumped", version: 2)]
public sealed record ParcelLabelledV2(Guid ParcelId, Guid LabelId) : IIntegrationEvent;

// Compatible: the CLR type was renamed from CourierAssigned, but the wire identity and the payload are unchanged.
[IntegrationEvent("carebridge.fixture.unchanged", version: 1)]
public sealed record CourierAllocated(Guid ParcelId, Guid CourierId, DateTimeOffset AssignedAt) : IIntegrationEvent;

// Compatible: a new event with no committed schema yet.
[IntegrationEvent("carebridge.fixture.brand-new", version: 1)]
public sealed record DepotOpened(Guid DepotId, DateTimeOffset OpenedAt) : IIntegrationEvent;
