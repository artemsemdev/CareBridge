using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Authorization.Policy;
using Microsoft.AspNetCore.Http;

namespace CareBridge.BuildingBlocks.Testing.Auth;

/// <summary>
/// Lets the authorization-matrix tests ask "would this caller be let through?" without running the endpoint. It wraps the
/// default <see cref="IAuthorizationMiddlewareResultHandler"/>. A request that carries <see cref="RequestHeader"/> and
/// that the real authorization middleware has authorized is answered with <c>204</c> and <see cref="ResponseHeader"/>
/// instead of reaching the endpoint; everything else, including every <c>401</c> and <c>403</c>, is handled by the
/// default handler unchanged.
/// </summary>
/// <remarks>
/// Authentication (the real <c>JwtBearer</c> handler) and authorization (the real policies) both still decide. The
/// probe only spares the matrix a database and valid request bodies: the endpoints' own behavior is what the feature
/// tests cover. Registered by <see cref="TestSecurityWebHostBuilderExtensions.UseCareBridgeTestTokens"/>.
/// </remarks>
public sealed class AuthorizationProbe : IAuthorizationMiddlewareResultHandler
{
    /// <summary>The request header that asks for the probe.</summary>
    public const string RequestHeader = "X-CareBridge-Authorization-Probe";

    /// <summary>The response header of a request the probe stopped after authorization succeeded.</summary>
    public const string ResponseHeader = "X-CareBridge-Authorization-Probe-Result";

    /// <summary>The value of <see cref="ResponseHeader"/>.</summary>
    public const string Authorized = "authorized";

    private readonly AuthorizationMiddlewareResultHandler _default = new();

    /// <inheritdoc />
    public Task HandleAsync(RequestDelegate next, HttpContext context, AuthorizationPolicy policy, PolicyAuthorizationResult authorizeResult)
    {
        ArgumentNullException.ThrowIfNull(context);
        ArgumentNullException.ThrowIfNull(authorizeResult);

        if (authorizeResult.Succeeded && context.Request.Headers.ContainsKey(RequestHeader))
        {
            context.Response.StatusCode = StatusCodes.Status204NoContent;
            context.Response.Headers[ResponseHeader] = Authorized;
            return Task.CompletedTask;
        }

        return _default.HandleAsync(next, context, policy, authorizeResult);
    }
}
