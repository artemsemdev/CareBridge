using System.Collections.Concurrent;
using System.Diagnostics.CodeAnalysis;
using System.Reflection;
using System.Text.RegularExpressions;

namespace CareBridge.BuildingBlocks.Contracts;

/// <summary>
/// The contract identity of an integration event type, read from its <see cref="IntegrationEventAttribute"/>:
/// the wire type name, the version and the names derived from them.
/// </summary>
/// <remarks>
/// The messaging building block (#39) uses <see cref="MessageTypeName"/> as the message type alias on the bus, and the
/// contract tests use <see cref="SchemaFileName"/> for the exported JSON Schema. Both are derived from the attribute
/// only, never from the CLR type name.
/// </remarks>
public sealed partial class IntegrationEventDescriptor
{
    private static readonly ConcurrentDictionary<System.Type, IntegrationEventDescriptor> Cache = new();

    private IntegrationEventDescriptor(System.Type clrType, string type, int version, string context)
    {
        ClrType = clrType;
        Type = type;
        Version = version;
        Context = context;
    }

    /// <summary>Gets the CLR type of the event. It is not part of the contract.</summary>
    public System.Type ClrType { get; }

    /// <summary>Gets the wire type name, for example <c>carebridge.care-management.case-opened</c>.</summary>
    public string Type { get; }

    /// <summary>Gets the payload version, starting at 1.</summary>
    public int Version { get; }

    /// <summary>Gets the producing bounded context, taken from the type name, for example <c>care-management</c>.</summary>
    public string Context { get; }

    /// <summary>Gets the CloudEvents <c>source</c> of the event: <c>/carebridge/&lt;context&gt;</c>.</summary>
    public string Source => $"/carebridge/{Context}";

    /// <summary>
    /// Gets the versioned message type name used on the bus, for example <c>carebridge.care-management.case-opened.v1</c>.
    /// </summary>
    public string MessageTypeName => $"{Type}.v{Version}";

    /// <summary>
    /// Gets the file name of the exported JSON Schema in <c>contracts/events/</c>, for example
    /// <c>carebridge.care-management.case-opened.v1.schema.json</c>.
    /// </summary>
    public string SchemaFileName => $"{MessageTypeName}.schema.json";

    /// <summary>Gets the descriptor of <typeparamref name="TEvent"/>.</summary>
    /// <typeparam name="TEvent">The integration event type.</typeparam>
    /// <returns>The descriptor.</returns>
    /// <exception cref="InvalidOperationException">The type does not declare a valid contract identity.</exception>
    public static IntegrationEventDescriptor For<TEvent>()
        where TEvent : class, IIntegrationEvent => For(typeof(TEvent));

    /// <summary>Gets the descriptor of an integration event type.</summary>
    /// <param name="eventType">The integration event type.</param>
    /// <returns>The descriptor.</returns>
    /// <exception cref="InvalidOperationException">The type does not declare a valid contract identity.</exception>
    public static IntegrationEventDescriptor For(System.Type eventType)
    {
        ArgumentNullException.ThrowIfNull(eventType);

        return TryCreate(eventType, out var descriptor, out var error)
            ? descriptor
            : throw new InvalidOperationException(error);
    }

    /// <summary>
    /// Reads and validates the contract identity of a type without throwing.
    /// </summary>
    /// <param name="eventType">The type to inspect.</param>
    /// <param name="descriptor">The descriptor, when the type is a valid integration event.</param>
    /// <param name="error">Why the type is not a valid integration event, otherwise <see langword="null"/>.</param>
    /// <returns><see langword="true"/> when the type is a valid integration event.</returns>
    public static bool TryCreate(
        System.Type eventType,
        [NotNullWhen(true)] out IntegrationEventDescriptor? descriptor,
        [NotNullWhen(false)] out string? error)
    {
        ArgumentNullException.ThrowIfNull(eventType);

        if (Cache.TryGetValue(eventType, out descriptor))
        {
            error = null;
            return true;
        }

        error = Validate(eventType, out var attribute, out var context);
        if (error is not null)
        {
            descriptor = null;
            return false;
        }

        descriptor = Cache.GetOrAdd(eventType, new IntegrationEventDescriptor(eventType, attribute!.Type, attribute.Version, context!));
        return true;
    }

    /// <summary>Checks whether a wire type name follows <c>carebridge.&lt;context&gt;.&lt;event&gt;</c> in kebab-case.</summary>
    /// <param name="type">The wire type name.</param>
    /// <returns><see langword="true"/> when the name is valid.</returns>
    public static bool IsValidTypeName(string? type) => type is not null && TypeNamePattern().IsMatch(type);

    /// <inheritdoc />
    public override string ToString() => MessageTypeName;

    private static string? Validate(System.Type eventType, out IntegrationEventAttribute? attribute, out string? context)
    {
        attribute = null;
        context = null;

        if (!typeof(IIntegrationEvent).IsAssignableFrom(eventType))
        {
            return $"{eventType.FullName} does not implement {nameof(IIntegrationEvent)}.";
        }

        if (!eventType.IsClass || eventType.IsAbstract || eventType.ContainsGenericParameters)
        {
            return $"{eventType.FullName} must be a concrete, non-generic class or record to be an integration event.";
        }

        attribute = eventType.GetCustomAttribute<IntegrationEventAttribute>(inherit: false);
        if (attribute is null)
        {
            return $"{eventType.FullName} implements {nameof(IIntegrationEvent)} but has no [IntegrationEvent(\"carebridge.<context>.<event>\", version: N)] attribute.";
        }

        var match = TypeNamePattern().Match(attribute.Type ?? string.Empty);
        if (!match.Success)
        {
            return $"{eventType.FullName} declares the type name \"{attribute.Type}\", which does not follow carebridge.<context>.<event> in lowercase kebab-case.";
        }

        if (attribute.Version < 1)
        {
            return $"{eventType.FullName} declares version {attribute.Version}; versions start at 1.";
        }

        context = match.Groups["context"].Value;
        return null;
    }

    [GeneratedRegex(@"^carebridge\.(?<context>[a-z][a-z0-9]*(?:-[a-z0-9]+)*)\.[a-z][a-z0-9]*(?:-[a-z0-9]+)*$", RegexOptions.CultureInvariant)]
    private static partial Regex TypeNamePattern();
}
