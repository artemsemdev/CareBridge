using System.Diagnostics;
using System.Text.Json;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Http.Json;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Options;

namespace CareBridge.BuildingBlocks.Api.Errors;

/// <summary>
/// Adds the CareBridge fields to every ProblemDetails written through <see cref="IProblemDetailsService"/>:
/// validation failures, <see cref="ApiProblems"/> results, status-code pages and unhandled exceptions.
/// </summary>
internal static class ProblemDetailsEnricher
{
    /// <summary>The extension member that carries the W3C trace id.</summary>
    public const string TraceIdKey = "traceId";

    public static void Enrich(ProblemDetailsContext context)
    {
        var request = context.HttpContext.Request;

        // RFC 9457 'instance' is a URI reference that identifies this occurrence. The path is enough to find the
        // request in the logs together with traceId; the query string is left out because it can carry PII.
        context.ProblemDetails.Instance ??= $"{request.PathBase}{request.Path}";

        // The 32-hex-digit W3C trace id, the value the Aspire dashboard and Azure Monitor search by. ASP.NET Core's
        // default (Activity.Id) is the whole traceparent; the plain trace id is easier to paste into a trace search.
        context.ProblemDetails.Extensions[TraceIdKey] = CurrentTraceId(context.HttpContext);

        if (context.ProblemDetails is HttpValidationProblemDetails validation)
        {
            var namingPolicy = context.HttpContext.RequestServices.GetService<IOptions<JsonOptions>>()?.Value
                .SerializerOptions.PropertyNamingPolicy;
            ApplyNamingPolicy(validation.Errors, namingPolicy);
        }
    }

    public static string CurrentTraceId(HttpContext httpContext) =>
        Activity.Current is { } activity && activity.TraceId != default
            ? activity.TraceId.ToHexString()
            : httpContext.TraceIdentifier;

    /// <summary>
    /// Built-in validation keys errors by CLR member path (<c>Customer.ShippingAddress.Street</c>,
    /// <c>Items[0].Name</c>). Clients see JSON names, so each identifier segment is converted with the app's JSON
    /// naming policy (camelCase by default): <c>customer.shippingAddress.street</c>, <c>items[0].name</c>.
    /// Keys that are not member paths, such as a header name (<c>Idempotency-Key</c>), are left unchanged.
    /// <c>[JsonPropertyName]</c> overrides are not applied.
    /// </summary>
    internal static void ApplyNamingPolicy(IDictionary<string, string[]> errors, JsonNamingPolicy? namingPolicy)
    {
        if (namingPolicy is null || errors.Count == 0)
        {
            return;
        }

        var renamed = new List<KeyValuePair<string, string[]>>(errors.Count);
        foreach (var (key, messages) in errors)
        {
            renamed.Add(new(ConvertPath(key, namingPolicy), messages));
        }

        errors.Clear();
        foreach (var (key, messages) in renamed)
        {
            errors[key] = errors.TryGetValue(key, out var existing) ? [.. existing, .. messages] : messages;
        }
    }

    private static string ConvertPath(string path, JsonNamingPolicy namingPolicy)
    {
        var segments = path.Split('.');
        for (var i = 0; i < segments.Length; i++)
        {
            var segment = segments[i];
            var indexStart = segment.IndexOf('[', StringComparison.Ordinal);
            var name = indexStart < 0 ? segment : segment[..indexStart];
            if (!IsIdentifier(name))
            {
                return path;
            }

            segments[i] = namingPolicy.ConvertName(name) + (indexStart < 0 ? string.Empty : segment[indexStart..]);
        }

        return string.Join('.', segments);
    }

    private static bool IsIdentifier(string name) =>
        name.Length > 0
        && (char.IsLetter(name[0]) || name[0] == '_')
        && name.All(character => char.IsLetterOrDigit(character) || character == '_');
}
