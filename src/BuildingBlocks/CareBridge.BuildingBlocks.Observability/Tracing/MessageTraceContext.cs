using System.Diagnostics;
using System.Text;
using OpenTelemetry;
using OpenTelemetry.Context.Propagation;

namespace CareBridge.BuildingBlocks.Observability.Tracing;

/// <summary>
/// Carries the W3C trace context (<c>traceparent</c>, <c>tracestate</c>) and baggage through message headers, so the
/// span that handles a message continues the trace of the span that published it. Transport-agnostic: it works on any
/// <c>string</c>-keyed header dictionary, such as RabbitMQ basic properties.
/// </summary>
/// <remarks>
/// <para>
/// Wolverine already does this for the v2 Service Bus path (ADR-016 §5). Use this class for any other transport.
/// </para>
/// <para>
/// By default it uses <see cref="Propagators.DefaultTextMapPropagator"/>, which the OpenTelemetry SDK sets to W3C trace
/// context plus baggage when a host calls <c>AddServiceDefaults()</c> or <c>ConfigureOpenTelemetry()</c>. Without the
/// SDK the default propagator is a no-op and nothing is injected; pass a propagator explicitly where that matters.
/// </para>
/// </remarks>
public static class MessageTraceContext
{
    /// <summary>The W3C header that carries the trace id, the parent span id and the sampling flag.</summary>
    public const string TraceParentHeader = "traceparent";

    /// <summary>The W3C header that carries vendor-specific trace state.</summary>
    public const string TraceStateHeader = "tracestate";

    /// <summary>
    /// Writes <paramref name="context"/> (and the current baggage) into <paramref name="headers"/>. Does nothing when
    /// <paramref name="context"/> is <see langword="default"/>, that is, when nothing is being traced.
    /// </summary>
    /// <param name="context">The producer span's context, usually <c>activity.Context</c>.</param>
    /// <param name="headers">The outgoing message headers.</param>
    /// <param name="propagator">The propagator; <see cref="Propagators.DefaultTextMapPropagator"/> when <see langword="null"/>.</param>
    public static void Inject(ActivityContext context, IDictionary<string, object?> headers, TextMapPropagator? propagator = null)
    {
        ArgumentNullException.ThrowIfNull(headers);

        if (context == default)
        {
            return;
        }

        (propagator ?? Propagators.DefaultTextMapPropagator)
            .Inject(new PropagationContext(context, Baggage.Current), headers, SetHeader);
    }

    /// <summary>
    /// Reads the trace context and baggage from <paramref name="headers"/>. The result's
    /// <see cref="PropagationContext.ActivityContext"/> is <see langword="default"/> when the message carries none.
    /// </summary>
    /// <param name="headers">The incoming message headers. Values may be <c>string</c> or UTF-8 <c>byte[]</c> (AMQP).</param>
    /// <param name="propagator">The propagator; <see cref="Propagators.DefaultTextMapPropagator"/> when <see langword="null"/>.</param>
    /// <returns>The extracted context.</returns>
    public static PropagationContext Extract(IDictionary<string, object?>? headers, TextMapPropagator? propagator = null)
    {
        if (headers is null || headers.Count == 0)
        {
            return default;
        }

        return (propagator ?? Propagators.DefaultTextMapPropagator).Extract(default, headers, GetHeader);
    }

    private static void SetHeader(IDictionary<string, object?> headers, string key, string value) => headers[key] = value;

    private static IEnumerable<string> GetHeader(IDictionary<string, object?> headers, string key)
    {
        if (!headers.TryGetValue(key, out var value))
        {
            return [];
        }

        // RabbitMQ delivers AMQP long-string headers as UTF-8 byte arrays.
        return value switch
        {
            string text => [text],
            byte[] bytes => [Encoding.UTF8.GetString(bytes)],
            ReadOnlyMemory<byte> memory => [Encoding.UTF8.GetString(memory.Span)],
            null => [],
            _ => [value.ToString() ?? string.Empty],
        };
    }
}
