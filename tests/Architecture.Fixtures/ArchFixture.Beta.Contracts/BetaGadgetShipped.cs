using ArchFixture.Beta.Domain;
using CareBridge.BuildingBlocks.Contracts;

namespace ArchFixture.Beta.Contracts;

/// <summary>An integration event that is clean on its own.</summary>
public sealed record BetaGadgetShipped(Guid GadgetId, DateTimeOffset ShippedAt) : IIntegrationEvent;

/// <summary>VIOLATION (Contracts depends on Domain): the event carries a domain aggregate.</summary>
public sealed record BetaGadgetLeaked(BetaGadget Gadget) : IIntegrationEvent;
