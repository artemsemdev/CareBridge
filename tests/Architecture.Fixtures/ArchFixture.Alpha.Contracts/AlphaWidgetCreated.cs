using CareBridge.BuildingBlocks.Contracts;

namespace ArchFixture.Alpha.Contracts;

/// <summary>A clean integration event: identifiers and dates only.</summary>
public sealed record AlphaWidgetCreated(Guid WidgetId, DateTimeOffset CreatedAt) : IIntegrationEvent;
