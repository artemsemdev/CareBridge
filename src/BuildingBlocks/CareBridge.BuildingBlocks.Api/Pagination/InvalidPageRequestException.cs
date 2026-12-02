using Microsoft.AspNetCore.Http;

namespace CareBridge.BuildingBlocks.Api.Pagination;

/// <summary>
/// Thrown when a page request is invalid: a cursor that is malformed, modified or issued for another listing, or a
/// page size out of range. The API exception handler turns it into a <c>400</c> validation problem keyed by
/// <see cref="ParameterName"/>.
/// </summary>
public sealed class InvalidPageRequestException : BadHttpRequestException
{
    /// <summary>Initializes a new instance of the <see cref="InvalidPageRequestException"/> class.</summary>
    /// <param name="parameterName">The query parameter that is invalid, for example <c>cursor</c>.</param>
    /// <param name="message">A message that is safe to show to the client.</param>
    public InvalidPageRequestException(string parameterName, string message)
        : base(message, StatusCodes.Status400BadRequest)
    {
        ParameterName = parameterName;
    }

    /// <summary>Gets the query parameter that is invalid.</summary>
    public string ParameterName { get; }
}
