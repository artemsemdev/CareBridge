namespace CareBridge.BuildingBlocks.Contracts;

/// <summary>
/// Marks a type as an integration event: a message that one bounded context publishes and other
/// contexts consume. Integration events are the only types that contexts share (ADR-014).
/// </summary>
/// <remarks>
/// <para>
/// Every concrete integration event also carries an <see cref="IntegrationEventAttribute"/> that pins its wire type
/// name and version, so the name on the wire never depends on the CLR type name. The payload follows the PHI policy:
/// identifiers, codes, statuses and timestamps only. See <c>docs/architecture/event-contract-policy.md</c>.
/// </para>
/// <para>
/// The event type is the payload (CloudEvents <c>data</c>) only. Message metadata such as the event id, source, time,
/// subject and trace context travels in the <see cref="IntegrationEventEnvelope{TEvent}"/>, not in the payload.
/// </para>
/// </remarks>
public interface IIntegrationEvent;
