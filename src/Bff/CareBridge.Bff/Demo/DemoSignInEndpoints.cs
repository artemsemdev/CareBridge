using CareBridge.Bff.Configuration;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Authentication.OpenIdConnect;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Routing;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

namespace CareBridge.Bff.Demo;

/// <summary>
/// The one-click sign-in as a demo persona (#100), mapped only when <see cref="BffDemoSignInOptions.Enabled"/> is on.
/// Off, the paths do not exist: they fall to the <c>/bff</c> catch-all, which answers <c>401</c> to an anonymous caller
/// and <c>404</c> to a signed-in one, and the persona passwords are not even configured.
/// </summary>
/// <remarks>
/// The sign-in is the normal authorization code flow with PKCE of <c>/bff/login</c>, with <c>login_hint</c> set to the
/// persona's user name. The only difference is who fills in the identity provider's login form: the BFF
/// (<see cref="DemoLoginAgent"/>), with the persona's password from its configuration, instead of the visitor. The SPA
/// gets back the URL of the BFF's own callback, with the code and the state, and navigates to it; the browser holds the
/// correlation and nonce cookies the challenge set, so the OIDC handler checks the state, the nonce and the PKCE verifier
/// and creates the session as always. The browser never sees a password or a token. The endpoint needs <c>X-CSRF: 1</c>
/// like every other <c>/bff</c> call, so another site cannot sign a visitor in as a persona (login CSRF).
/// </remarks>
internal static partial class DemoSignInEndpoints
{
    /// <summary>
    /// The <see cref="AuthenticationProperties.Items"/> key that carries the <c>login_hint</c> from the demo sign-in to the
    /// authorization request (<c>BffAuthenticationExtensions</c>), which removes it before the properties go into the state.
    /// </summary>
    public const string LoginHintItem = "CareBridge.Bff.LoginHint";

    public static IEndpointRouteBuilder MapDemoSignIn(this IEndpointRouteBuilder endpoints, BffDemoSignInOptions options)
    {
        ArgumentNullException.ThrowIfNull(options);
        if (!options.Enabled)
        {
            return endpoints;
        }

        endpoints.MapGet(BffPaths.DemoPersonas, GetPersonas).AllowAnonymous();
        endpoints.MapPost(BffPaths.DemoSignIn, SignInAsync).AllowAnonymous();
        return endpoints;
    }

    /// <summary><c>GET /bff/demo/personas</c>: the keys of the personas a visitor may sign in as. Never a user name or a password.</summary>
    private static IResult GetPersonas(IOptions<BffOptions> options) =>
        Results.Ok(new DemoPersonasResponse([.. options.Value.DemoSignIn.Personas.Keys.Order(StringComparer.Ordinal)]));

    /// <summary>
    /// <c>POST /bff/demo/sign-in</c> with <c>X-CSRF: 1</c> and <c>{ persona, returnUrl }</c>: signs the persona in at the
    /// identity provider and returns <c>{ redirectUrl }</c>, the BFF's callback, for the browser to navigate to.
    /// </summary>
    private static async Task<IResult> SignInAsync(
        HttpContext httpContext,
        DemoSignInRequest? body,
        IOptions<BffOptions> options,
        DemoLoginAgent agent,
        ILoggerFactory loggerFactory)
    {
        var bff = options.Value;
        if (body?.Persona is not { } key || !bff.DemoSignIn.Personas.TryGetValue(key, out var persona)
            || string.IsNullOrEmpty(persona.UserName) || string.IsNullOrEmpty(persona.Password))
        {
            return Problem(StatusCodes.Status400BadRequest, "Unknown persona", "There is no demo persona with this key.");
        }

        if (httpContext.User.Identity?.IsAuthenticated == true)
        {
            return Problem(StatusCodes.Status409Conflict, "Already signed in", "Sign out before signing in as another persona.");
        }

        var target = BffPaths.IsLocalUrl(body.ReturnUrl) ? body.ReturnUrl! : "/";
        var properties = new AuthenticationProperties { RedirectUri = target };
        properties.Items[LoginHintItem] = persona.UserName;

        // The challenge of /bff/login: state, nonce and PKCE, the correlation and nonce cookies on this response, and the
        // authorization request pushed to the identity provider when it offers PAR. It ends with a redirect, which is
        // taken back: the BFF follows it itself.
        await httpContext.ChallengeAsync(OpenIdConnectDefaults.AuthenticationScheme, properties).ConfigureAwait(false);
        var response = httpContext.Response;
        var location = response.Headers.Location.ToString();
        response.Headers.Location = default;
        response.StatusCode = StatusCodes.Status200OK;

        var logger = loggerFactory.CreateLogger(typeof(DemoSignInEndpoints));
        if (!Uri.TryCreate(location, UriKind.Absolute, out var authorizationUrl) || !Uri.TryCreate(bff.Authority, UriKind.Absolute, out var authority))
        {
            LogNoAuthorizationRequest(logger, key);
            return Problem(StatusCodes.Status502BadGateway, "Demo sign-in failed", "The identity provider could not be reached.");
        }

        // The redirect URI the handler sent: the request's own origin and path base, then /signin-oidc.
        var request = httpContext.Request;
        var callback = new Uri($"{request.Scheme}://{request.Host.Value}{request.PathBase}{BffPaths.SignInCallback}");
        var signedIn = await agent.SignInAsync(authorizationUrl, authority, callback, persona.UserName, persona.Password, httpContext.RequestAborted)
            .ConfigureAwait(false);
        if (signedIn is null)
        {
            return Problem(StatusCodes.Status502BadGateway, "Demo sign-in failed", "The identity provider did not sign the persona in.");
        }

        LogSignedIn(logger, key);
        return Results.Ok(new DemoSignInResponse(signedIn.PathAndQuery));
    }

    private static IResult Problem(int status, string title, string detail) =>
        Results.Problem(statusCode: status, title: title, detail: detail);

    [LoggerMessage(EventId = 81, Level = LogLevel.Information, Message = "Demo sign-in: the identity provider signed in persona {Persona}.")]
    private static partial void LogSignedIn(ILogger logger, string persona);

    [LoggerMessage(EventId = 82, Level = LogLevel.Warning, Message = "Demo sign-in of persona {Persona}: the challenge produced no authorization URL.")]
    private static partial void LogNoAuthorizationRequest(ILogger logger, string persona);
}

/// <summary>The body of <c>POST /bff/demo/sign-in</c>.</summary>
/// <param name="Persona">The persona's key, for example <c>dr-lee</c>.</param>
/// <param name="ReturnUrl">Where the browser goes once signed in; a local URL, else <c>/</c>.</param>
public sealed record DemoSignInRequest(string? Persona, string? ReturnUrl);

/// <summary>The answer of <c>POST /bff/demo/sign-in</c>.</summary>
/// <param name="RedirectUrl">The BFF's sign-in callback with the code and the state: a local URL to navigate to.</param>
public sealed record DemoSignInResponse(string RedirectUrl);

/// <summary>The answer of <c>GET /bff/demo/personas</c>.</summary>
/// <param name="Personas">The keys of the personas, for example <c>cora</c> and <c>dr-lee</c>.</param>
public sealed record DemoPersonasResponse(IReadOnlyList<string> Personas);
