using CareBridge.BuildingBlocks.Testing.Auth;

namespace Bff.Tests;

/// <summary>
/// Deny by default (ADR-018 §3) with the authorization audit of the security building block (#50): every BFF endpoint
/// needs a session, except the BFF's explicit allow-list. The BFF authorizes by session only; permissions are enforced
/// by the context services behind it, so the audit's permission rules do not apply here and the BFF has no matrix.
/// </summary>
public sealed class EndpointAuthorizationTests(SpaBffHost host) : IClassFixture<SpaBffHost>
{
    /// <summary>The routes that may be anonymous in the BFF.</summary>
    public static readonly IReadOnlyList<string> AnonymousAllowList =
    [
        .. EndpointAuthorizationAudit.AnonymousAllowList, // the health probes
        "/bff/login",                // starts the sign-in
        "/bff/logout",               // succeeds even when the session has already expired
        "/bff/logout/end-session",   // the navigation to the identity provider's logout
        "/bff/demo/status",          // the demo banner (#99, #100): synthetic flag, seed, last reset; no patient or user data
        "{*path:nonfile}",           // the SPA shell, index.html: the post-login navigation carries no SameSite=Strict cookie
        "{**path:file}",             // 404 for a file the SPA build does not contain
    ];

    /// <summary>The endpoints that need a session and no more: the BFF's own and the proxied routes.</summary>
    private static readonly string[] SessionOnly =
    [
        "/bff/user",
        "/bff/hubs/live",            // the live hub (#81): its connect request
        "/bff/hubs/live/negotiate",  // and its negotiate request
        "/api/{**rest}",             // 404 for an unknown context
        "/fhir/{**rest}",            // 404 for a FHIR path no context serves (#114)
        "/bff/{**rest}",             // 404 for an unknown BFF endpoint
    ];

    [Fact]
    public async Task OnlyTheAllowList_IsAnonymous_AndTheFallbackPolicyDeniesAnonymousCallers()
    {
        var problems = await EndpointAuthorizationAudit.FindProblemsAsync(host.Factory.Services, [], AnonymousAllowList);

        // The rules that apply to the BFF: no anonymous endpoint outside the allow-list, anonymous health probes, and a
        // fallback policy that requires an authenticated user.
        problems.ShouldNotContain(problem => problem.Contains("allows anonymous access", StringComparison.Ordinal));
        problems.ShouldNotContain(problem => problem.Contains("health probe", StringComparison.Ordinal));
        problems.ShouldNotContain(problem => problem.Contains("fallback policy", StringComparison.Ordinal));

        var anonymous = EndpointAuthorizationAudit.Discover(host.Factory.Services)
            .Where(endpoint => endpoint.AllowsAnonymous)
            .Select(endpoint => endpoint.Route)
            .Distinct()
            .ToList();
        anonymous.ShouldBe(AnonymousAllowList.Select(RouteTemplates.Normalize), ignoreOrder: true);
    }

    [Fact]
    public void EveryOtherEndpoint_RequiresASession()
    {
        var endpoints = EndpointAuthorizationAudit.Discover(host.Factory.Services)
            .Where(endpoint => !endpoint.AllowsAnonymous)
            .ToList();

        // Authentication is the only requirement: YARP's "default" policy on the proxied routes, a bare
        // RequireAuthorization() on /bff/user, and the fallback policy everywhere else. No roles, no other policies.
        endpoints.SelectMany(endpoint => endpoint.OtherAuthorization).ShouldAllBe(description =>
            (description.Contains("policy 'default'", StringComparison.Ordinal) || description.Contains("policy ''", StringComparison.Ordinal))
            && description.Contains("roles ''", StringComparison.Ordinal));

        var proxied = endpoints
            .Where(endpoint => endpoint.Route.StartsWith("/api/", StringComparison.Ordinal) || endpoint.Route.StartsWith("/fhir/r4", StringComparison.Ordinal))
            .Where(endpoint => !SessionOnly.Contains(endpoint.Route))
            .ToList();
        proxied.ShouldNotBeEmpty();
        proxied.ShouldAllBe(endpoint => endpoint.OtherAuthorization.Count > 0);

        endpoints.Except(proxied).Select(endpoint => endpoint.Route).Distinct()
            .ShouldBe(SessionOnly.Select(RouteTemplates.Normalize), ignoreOrder: true);
    }
}
