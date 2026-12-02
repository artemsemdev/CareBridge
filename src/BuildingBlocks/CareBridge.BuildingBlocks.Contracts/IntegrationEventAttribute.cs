namespace CareBridge.BuildingBlocks.Contracts;

/// <summary>
/// Declares the stable wire type name and the payload version of an integration event.
/// </summary>
/// <remarks>
/// <para>
/// The type name follows <c>carebridge.&lt;context&gt;.&lt;event&gt;</c> in lowercase kebab-case, for example
/// <c>carebridge.care-management.case-opened</c>. It becomes the CloudEvents <c>type</c>, and together with the
/// version it names the message on the bus (<c>carebridge.care-management.case-opened.v1</c>) and the schema file
/// (<c>contracts/events/carebridge.care-management.case-opened.v1.schema.json</c>). Renaming or moving the CLR type
/// therefore never changes the contract.
/// </para>
/// <para>
/// Within one version only additive, optional changes are allowed. A breaking change needs a new version (or a new
/// type name), declared on a new CLR type. See <c>docs/architecture/event-contract-policy.md</c>.
/// </para>
/// <example>
/// <code>
/// [IntegrationEvent("carebridge.care-management.case-opened", version: 1)]
/// public sealed record CaseOpened(Guid CaseId, DateTimeOffset OpenedAt) : IIntegrationEvent;
/// </code>
/// </example>
/// </remarks>
/// <param name="type">The wire type name, for example <c>carebridge.care-management.case-opened</c>.</param>
/// <param name="version">The payload version, starting at 1.</param>
[AttributeUsage(AttributeTargets.Class, AllowMultiple = false, Inherited = false)]
public sealed class IntegrationEventAttribute(string type, int version) : Attribute
{
    /// <summary>Gets the wire type name (CloudEvents <c>type</c>), without the version.</summary>
    public string Type { get; } = type;

    /// <summary>Gets the payload version (CloudEvents extension <c>dataversion</c>).</summary>
    public int Version { get; } = version;
}
