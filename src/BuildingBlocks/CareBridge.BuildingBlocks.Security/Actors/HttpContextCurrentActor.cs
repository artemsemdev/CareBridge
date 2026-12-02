using Microsoft.AspNetCore.Http;

namespace CareBridge.BuildingBlocks.Security.Actors;

/// <summary>Reads the actor from <c>HttpContext.User</c>, which only the JwtBearer handler sets.</summary>
/// <param name="httpContextAccessor">The HTTP context accessor.</param>
internal sealed class HttpContextCurrentActor(IHttpContextAccessor httpContextAccessor) : ICurrentActor
{
    public Actor? Actor => Security.Actor.FromPrincipal(httpContextAccessor.HttpContext?.User);
}
