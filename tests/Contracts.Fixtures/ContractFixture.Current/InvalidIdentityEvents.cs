using CareBridge.BuildingBlocks.Contracts;

namespace ContractFixture.Current;

// Integration events with an invalid contract identity. The catalog must report each of them.

/// <summary>Has no [IntegrationEvent] attribute, so its wire name would depend on the CLR name.</summary>
public sealed record UnlabelledEvent(Guid ItemId) : IIntegrationEvent;

/// <summary>Uses a type name that is not carebridge.&lt;context&gt;.&lt;event&gt; in kebab-case.</summary>
[IntegrationEvent("CareBridge.Fixture.BadlyNamed", version: 1)]
public sealed record BadlyNamedEvent(Guid ItemId) : IIntegrationEvent;

/// <summary>Uses version 0; versions start at 1.</summary>
[IntegrationEvent("carebridge.fixture.zero-version", version: 0)]
public sealed record ZeroVersionEvent(Guid ItemId) : IIntegrationEvent;

/// <summary>Declares the same type name and version as <see cref="DuplicateSecond"/>.</summary>
[IntegrationEvent("carebridge.fixture.duplicate", version: 1)]
public sealed record DuplicateFirst(Guid ItemId) : IIntegrationEvent;

/// <summary>Declares the same type name and version as <see cref="DuplicateFirst"/>.</summary>
[IntegrationEvent("carebridge.fixture.duplicate", version: 1)]
public sealed record DuplicateSecond(Guid ItemId) : IIntegrationEvent;

/// <summary>Is not public, so other contexts could not consume it.</summary>
[IntegrationEvent("carebridge.fixture.hidden", version: 1)]
internal sealed record HiddenEvent(Guid ItemId) : IIntegrationEvent;
