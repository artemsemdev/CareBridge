using System.Text.Json;
using System.Text.Json.Serialization;
using System.Text.Json.Serialization.Metadata;

namespace CareBridge.BuildingBlocks.Contracts;

/// <summary>
/// The JSON wire format of integration events. Producers, consumers and the schema export use the same options,
/// so the exported JSON Schema describes exactly what travels on the bus.
/// </summary>
/// <remarks>
/// <list type="bullet">
/// <item>Property names are camelCase (<see cref="JsonSerializerDefaults.Web"/>).</item>
/// <item>Enums are written as their member names, never as numbers. Numbers are JSON numbers, never strings.</item>
/// <item>Constructor parameters without a default value are required, and non-nullable reference types must not be
/// <see langword="null"/>. A payload that breaks either rule fails to deserialize, which the messaging building block
/// treats as a non-transient contract violation (dead-lettered, not retried).</item>
/// <item>Unknown properties are ignored, so consumers tolerate additive changes (tolerant reader).</item>
/// </list>
/// </remarks>
public static class IntegrationEventJson
{
    /// <summary>The media type of an event payload (CloudEvents <c>datacontenttype</c>).</summary>
    public const string ContentType = "application/json";

    /// <summary>Gets the read-only serializer options for event payloads and envelopes.</summary>
    public static JsonSerializerOptions Options { get; } = CreateOptions();

    private static JsonSerializerOptions CreateOptions()
    {
        var options = new JsonSerializerOptions(JsonSerializerDefaults.Web)
        {
            // The web defaults also accept numbers written as strings; events use plain JSON numbers only.
            NumberHandling = JsonNumberHandling.Strict,
            RespectNullableAnnotations = true,
            RespectRequiredConstructorParameters = true,
            TypeInfoResolver = new DefaultJsonTypeInfoResolver(),
        };
        options.Converters.Add(new JsonStringEnumConverter(namingPolicy: null, allowIntegerValues: false));
        options.MakeReadOnly();
        return options;
    }
}
