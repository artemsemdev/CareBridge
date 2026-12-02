namespace CareBridge.BuildingBlocks.Contracts;

/// <summary>
/// Marks a type as an integration event: a message that one bounded context publishes and other
/// contexts consume. Integration events are the only types that contexts share (ADR-014).
/// </summary>
/// <remarks>
/// This is a marker only. The event envelope, versioning rules and schema export arrive with #40.
/// </remarks>
public interface IIntegrationEvent;
