using System.Globalization;
using Microsoft.AspNetCore.Http;
using Microsoft.Net.Http.Headers;

namespace CareBridge.BuildingBlocks.Api.Concurrency;

/// <summary>
/// Strong entity tags (RFC 9110, section 8.8.3) made from a resource's version, and the <c>If-Match</c> check of an
/// optimistic-concurrency update. A context reads the version from its row (for example PostgreSQL's <c>xmin</c>, the
/// data building block's concurrency token), sends it as <c>ETag</c> and compares it with the client's <c>If-Match</c>
/// before it changes the resource:
/// <code>
/// var etag = EntityTags.FromVersion(version);
/// switch (httpContext.Request.CheckIfMatch(etag))
/// {
///     case IfMatchResult.Missing: return ApiProblems.PreconditionRequired("...");   // 428
///     case IfMatchResult.Failed: return ApiProblems.PreconditionFailed("...");      // 412
/// }
/// </code>
/// </summary>
public static class EntityTags
{
    /// <summary>Formats a version as a strong entity tag: the decimal number in double quotes, for example <c>"4711"</c>.</summary>
    /// <param name="version">The version of the resource.</param>
    /// <returns>The entity tag, quotes included.</returns>
    public static string FromVersion(ulong version) => $"\"{version.ToString(CultureInfo.InvariantCulture)}\"";

    /// <summary>Sets the <c>ETag</c> response header.</summary>
    /// <param name="response">The response.</param>
    /// <param name="entityTag">The entity tag, quotes included (<see cref="FromVersion"/>).</param>
    public static void SetEntityTag(this HttpResponse response, string entityTag)
    {
        ArgumentNullException.ThrowIfNull(response);
        ArgumentException.ThrowIfNullOrWhiteSpace(entityTag);

        response.Headers.ETag = entityTag;
    }

    /// <summary>
    /// Evaluates the request's <c>If-Match</c> header against the current entity tag with the strong comparison that
    /// RFC 9110 requires for <c>If-Match</c>: a weak tag (<c>W/"..."</c>) never matches. <c>*</c> matches any current
    /// representation. A header that cannot be parsed matches nothing.
    /// </summary>
    /// <param name="request">The request.</param>
    /// <param name="currentEntityTag">The resource's current entity tag, quotes included.</param>
    /// <returns>Whether the header is missing, matches or fails.</returns>
    public static IfMatchResult CheckIfMatch(this HttpRequest request, string currentEntityTag)
    {
        ArgumentNullException.ThrowIfNull(request);
        ArgumentException.ThrowIfNullOrWhiteSpace(currentEntityTag);

        var values = request.Headers.IfMatch;
        if (values.Count == 0 || values.All(string.IsNullOrWhiteSpace))
        {
            return IfMatchResult.Missing;
        }

        if (!EntityTagHeaderValue.TryParseList(values, out var tags) || tags.Count == 0)
        {
            return IfMatchResult.Failed;
        }

        var current = EntityTagHeaderValue.Parse(currentEntityTag);
        return tags.Any(tag => tag.Equals(EntityTagHeaderValue.Any) || tag.Compare(current, useStrongComparison: true))
            ? IfMatchResult.Matched
            : IfMatchResult.Failed;
    }
}

/// <summary>The outcome of <see cref="EntityTags.CheckIfMatch"/>.</summary>
public enum IfMatchResult
{
    /// <summary>The request has no <c>If-Match</c> header: answer <c>428 Precondition Required</c> where it is required.</summary>
    Missing,

    /// <summary>The header names the current entity tag, or is <c>*</c>: go ahead.</summary>
    Matched,

    /// <summary>The header names other entity tags only: answer <c>412 Precondition Failed</c>.</summary>
    Failed,
}
