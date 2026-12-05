using System.Collections.Concurrent;
using System.Security.Cryptography;
using System.Text;
using CareBridge.BuildingBlocks.Testing.Auth;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Hosting.Server;
using Microsoft.AspNetCore.Hosting.Server.Features;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.WebUtilities;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Microsoft.IdentityModel.JsonWebTokens;
using Microsoft.IdentityModel.Tokens;

namespace Bff.Tests.Infrastructure;

/// <summary>
/// A small OpenID Connect provider on loopback Kestrel that the BFF's real OIDC handler talks to: discovery, JWKS,
/// authorization (code flow with PKCE S256, signs in <see cref="NextUser"/> without a form, or through a login form
/// shaped like Keycloak's when <see cref="LoginFormAccounts"/> is set), token (code, refresh and
/// RFC 8693 token exchange, <c>client_secret_post</c>), revocation (RFC 7009) and end session. It checks what the BFF
/// must send and records what it received, so the tests can assert on both sides.
/// </summary>
/// <remarks>The client secret is generated per instance; nothing is a fixed credential.</remarks>
public sealed class FakeOidcProvider : IAsyncDisposable
{
    /// <summary>The client ID the provider accepts.</summary>
    public const string ClientId = "carebridge-bff";

    private const string TokenExchangeGrant = "urn:ietf:params:oauth:grant-type:token-exchange";
    private const string AccessTokenType = "urn:ietf:params:oauth:token-type:access_token";

    private static readonly string[] ResponseTypes = ["code"];
    private static readonly string[] SubjectTypes = ["public"];
    private static readonly string[] SigningAlgorithms = [SecurityAlgorithms.RsaSha256];
    private static readonly string[] CodeChallengeMethods = ["S256"];
    private static readonly string[] ClientAuthMethods = ["client_secret_post"];

    private readonly WebApplication _app;
    private readonly RSA _rsa = RSA.Create(2048);
    private readonly RsaSecurityKey _key;
    private readonly JsonWebTokenHandler _tokens = new();
    private readonly ConcurrentDictionary<string, PendingCode> _codes = new(StringComparer.Ordinal);
    private readonly ConcurrentDictionary<string, Persona> _refreshTokens = new(StringComparer.Ordinal);
    private readonly ConcurrentDictionary<string, Persona> _accessTokens = new(StringComparer.Ordinal);
    private readonly ConcurrentQueue<TokenExchangeRequest> _exchanges = new();
    private readonly ConcurrentQueue<string> _revoked = new();
    private readonly ConcurrentQueue<string?> _endSessionHints = new();
    private readonly ConcurrentQueue<string> _authorizationScopes = new();
    private readonly ConcurrentQueue<string> _scopedRefreshes = new();
    private readonly ConcurrentQueue<string?> _loginHints = new();
    private readonly ConcurrentQueue<string> _formSignIns = new();
    private readonly ConcurrentDictionary<string, PendingLogin> _logins = new(StringComparer.Ordinal);
    private int _refreshCount;

    private FakeOidcProvider(WebApplication app)
    {
        _app = app;
        _key = new RsaSecurityKey(_rsa) { KeyId = "fake-oidc" };
        ClientSecret = WebEncoders.Base64UrlEncode(RandomNumberGenerator.GetBytes(24));
    }

    /// <summary>Gets the issuer, <c>http://127.0.0.1:{port}</c>.</summary>
    public Uri Authority { get; private set; } = null!;

    /// <summary>Gets the client secret generated for this instance.</summary>
    public string ClientSecret { get; }

    /// <summary>Gets or sets the persona the next authorization request signs in.</summary>
    public Persona NextUser { get; set; } = Personas.Cora;

    /// <summary>Gets or sets the lifetime of the access tokens it issues (<c>expires_in</c>).</summary>
    public TimeSpan AccessTokenLifetime { get; set; } = TimeSpan.FromMinutes(5);

    /// <summary>Gets or sets a value indicating whether refresh requests are refused (<c>invalid_grant</c>).</summary>
    public bool RefuseRefresh { get; set; }

    /// <summary>Gets the token exchange requests, in order.</summary>
    public IReadOnlyCollection<TokenExchangeRequest> Exchanges => _exchanges;

    /// <summary>Gets the refresh tokens revoked through the revocation endpoint.</summary>
    public IReadOnlyCollection<string> RevokedRefreshTokens => _revoked;

    /// <summary>Gets the <c>id_token_hint</c> of each end-session request.</summary>
    public IReadOnlyCollection<string?> EndSessionHints => _endSessionHints;

    /// <summary>Gets the <c>scope</c> of each authorization request.</summary>
    public IReadOnlyCollection<string> AuthorizationScopes => _authorizationScopes;

    /// <summary>Gets the <c>scope</c> of each refresh grant that asked for another resource (the Entra path, #60).</summary>
    public IReadOnlyCollection<string> ScopedRefreshes => _scopedRefreshes;

    /// <summary>Gets the <c>login_hint</c> of each authorization request (<see langword="null"/> when there was none).</summary>
    public IReadOnlyCollection<string?> LoginHints => _loginHints;

    /// <summary>Gets the user names that signed in successfully through the login form.</summary>
    public IReadOnlyCollection<string> FormSignIns => _formSignIns;

    /// <summary>
    /// Gets or sets the accounts of the login form, by user name. When set, the authorization endpoint answers with a
    /// login form like Keycloak's (<c>id="kc-form-login"</c>, a <c>Secure</c> login-session cookie) instead of signing in
    /// <see cref="NextUser"/>, and only these user names and passwords sign in.
    /// </summary>
    public IReadOnlyDictionary<string, (Persona User, string Password)>? LoginFormAccounts { get; set; }

    /// <summary>Gets the number of successful refresh grants.</summary>
    public int RefreshCount => Volatile.Read(ref _refreshCount);

    /// <summary>Starts a provider on a free loopback port.</summary>
    /// <returns>The running provider.</returns>
    public static async Task<FakeOidcProvider> StartAsync()
    {
        var builder = WebApplication.CreateSlimBuilder();
        builder.WebHost.UseKestrel().UseUrls("http://127.0.0.1:0");
        builder.Logging.ClearProviders();

        var provider = new FakeOidcProvider(builder.Build());
        provider.MapEndpoints();
        await provider._app.StartAsync();

        var address = provider._app.Services.GetRequiredService<IServer>().Features.Get<IServerAddressesFeature>()!.Addresses.First();
        provider.Authority = new Uri(address);
        return provider;
    }

    /// <summary>Creates an access token as the provider issues it, without a sign-in.</summary>
    /// <param name="persona">The user.</param>
    /// <param name="audience">The audience.</param>
    /// <returns>The JWT.</returns>
    public string CreateAccessToken(Persona persona, string audience) => CreateJwt(persona, audience, AccessTokenLifetime, extra: null);

    /// <inheritdoc />
    public async ValueTask DisposeAsync()
    {
        await _app.DisposeAsync();
        _rsa.Dispose();
    }

    private static string Base64UrlSha256(string value) =>
        WebEncoders.Base64UrlEncode(SHA256.HashData(Encoding.ASCII.GetBytes(value)));

    /// <summary>
    /// Reads the API out of an Entra delegated scope, <c>api://{tenant ID}/{api}/access_as_user</c>. The fake issues the
    /// token for that name; Entra issues v2 tokens with the API's client ID as the audience.
    /// </summary>
    private static bool TryGetApiAudience(string scope, out string audience)
    {
        audience = string.Empty;
        if (!Uri.TryCreate(scope, UriKind.Absolute, out var uri) || uri.Scheme != "api")
        {
            return false;
        }

        var segments = uri.AbsolutePath.Trim('/').Split('/');
        if (segments is not [var api, "access_as_user"] || string.IsNullOrEmpty(api))
        {
            return false;
        }

        audience = api;
        return true;
    }

    private static IResult TokenError(string error, string description) =>
        Results.Json(new Dictionary<string, string> { ["error"] = error, ["error_description"] = description }, statusCode: StatusCodes.Status400BadRequest);

    private void MapEndpoints()
    {
        _app.MapGet("/.well-known/openid-configuration", () => Results.Json(new Dictionary<string, object>
        {
            ["issuer"] = Issuer,
            ["authorization_endpoint"] = $"{Issuer}/authorize",
            ["token_endpoint"] = $"{Issuer}/token",
            ["jwks_uri"] = $"{Issuer}/jwks",
            ["end_session_endpoint"] = $"{Issuer}/logout",
            ["revocation_endpoint"] = $"{Issuer}/revoke",
            ["response_types_supported"] = ResponseTypes,
            ["subject_types_supported"] = SubjectTypes,
            ["id_token_signing_alg_values_supported"] = SigningAlgorithms,
            ["code_challenge_methods_supported"] = CodeChallengeMethods,
            ["token_endpoint_auth_methods_supported"] = ClientAuthMethods,
        }));

        _app.MapGet("/jwks", () =>
        {
            var parameters = _rsa.ExportParameters(includePrivateParameters: false);
            return Results.Json(new Dictionary<string, object>
            {
                ["keys"] = new[]
                {
                    new Dictionary<string, string>
                    {
                        ["kty"] = "RSA",
                        ["use"] = "sig",
                        ["alg"] = SecurityAlgorithms.RsaSha256,
                        ["kid"] = _key.KeyId,
                        ["n"] = WebEncoders.Base64UrlEncode(parameters.Modulus!),
                        ["e"] = WebEncoders.Base64UrlEncode(parameters.Exponent!),
                    },
                },
            });
        });

        _app.MapGet("/authorize", Authorize);
        _app.MapPost("/login-actions/authenticate", AuthenticateAsync);
        _app.MapPost("/token", TokenAsync);
        _app.MapPost("/revoke", RevokeAsync);
        _app.MapGet("/logout", (HttpRequest request) =>
        {
            _endSessionHints.Enqueue(request.Query["id_token_hint"].FirstOrDefault());
            var redirect = request.Query["post_logout_redirect_uri"].FirstOrDefault();
            if (string.IsNullOrEmpty(redirect))
            {
                return Results.Ok();
            }

            var state = request.Query["state"].FirstOrDefault();
            return Results.Redirect(state is null ? redirect : QueryHelpers.AddQueryString(redirect, "state", state));
        });
    }

    private string Issuer => Authority.ToString().TrimEnd('/');

    private IResult Authorize(HttpRequest request)
    {
        var query = request.Query;
        _authorizationScopes.Enqueue(query["scope"].ToString());
        if (query["client_id"] != ClientId
            || query["response_type"] != "code"
            || query["code_challenge_method"] != "S256"
            || string.IsNullOrEmpty(query["code_challenge"])
            || string.IsNullOrEmpty(query["redirect_uri"])
            || string.IsNullOrEmpty(query["state"])
            || string.IsNullOrEmpty(query["nonce"]))
        {
            return Results.BadRequest("The authorization request is not a code flow request with PKCE S256, state and nonce.");
        }

        _loginHints.Enqueue(query["login_hint"].FirstOrDefault());
        var login = new PendingLogin(query["code_challenge"]!, query["redirect_uri"]!, query["nonce"]!, query["state"]!);
        if (LoginFormAccounts is null)
        {
            return RedirectWithCode(NextUser, login);
        }

        // Keycloak's shape: a login-session cookie marked Secure even over plain HTTP, and a form whose action carries
        // the session code, HTML-encoded.
        var session = WebEncoders.Base64UrlEncode(RandomNumberGenerator.GetBytes(16));
        var sessionCode = WebEncoders.Base64UrlEncode(RandomNumberGenerator.GetBytes(16));
        _logins[sessionCode] = login with { Session = session };
        request.HttpContext.Response.Headers.Append("Set-Cookie", $"AUTH_SESSION_ID={session}; Path=/; Secure; HttpOnly");
        var action = $"{Issuer}/login-actions/authenticate?session_code={sessionCode}&amp;client_id={ClientId}";
        var hint = System.Net.WebUtility.HtmlEncode(query["login_hint"].FirstOrDefault() ?? string.Empty);
        return Results.Content(
            $"""
            <!DOCTYPE html>
            <html><body>
            <form id="kc-form-login" onsubmit="return true;" action="{action}" method="post">
              <input id="username" name="username" value="{hint}" type="text">
              <input id="password" name="password" type="password">
              <input type="hidden" id="id-hidden-input" name="credentialId">
              <input type="submit" value="Sign In">
            </form>
            </body></html>
            """,
            "text/html");
    }

    private async Task<IResult> AuthenticateAsync(HttpRequest request)
    {
        var form = await request.ReadFormAsync();
        if (!_logins.TryGetValue(request.Query["session_code"].ToString(), out var login)
            || request.Cookies["AUTH_SESSION_ID"] != login.Session)
        {
            return Results.BadRequest("Unknown login session, or its cookie is missing.");
        }

        var userName = form["username"].ToString();
        if (LoginFormAccounts is null
            || !LoginFormAccounts.TryGetValue(userName, out var account)
            || form["password"] != account.Password)
        {
            // Keycloak renders the form again with an error.
            return Results.Content("<html><body><form id=\"kc-form-login\" action=\"#\"></form>Invalid username or password.</body></html>", "text/html");
        }

        _logins.TryRemove(request.Query["session_code"].ToString(), out _);
        _formSignIns.Enqueue(userName);
        return RedirectWithCode(account.User, login);
    }

    private IResult RedirectWithCode(Persona user, PendingLogin login)
    {
        var code = WebEncoders.Base64UrlEncode(RandomNumberGenerator.GetBytes(24));
        _codes[code] = new PendingCode(user, login.CodeChallenge, login.RedirectUri, login.Nonce);
        return Results.Redirect(QueryHelpers.AddQueryString(
            login.RedirectUri,
            new Dictionary<string, string?> { ["code"] = code, ["state"] = login.State }));
    }

    private async Task<IResult> TokenAsync(HttpRequest request)
    {
        var form = await request.ReadFormAsync();
        if (form["client_id"] != ClientId || form["client_secret"] != ClientSecret)
        {
            return Results.Json(new Dictionary<string, string> { ["error"] = "invalid_client" }, statusCode: StatusCodes.Status401Unauthorized);
        }

        switch (form["grant_type"].ToString())
        {
            case "authorization_code":
                if (!_codes.TryRemove(form["code"].ToString(), out var pending))
                {
                    return TokenError("invalid_grant", "Unknown or used code.");
                }

                if (form["redirect_uri"] != pending.RedirectUri || Base64UrlSha256(form["code_verifier"].ToString()) != pending.CodeChallenge)
                {
                    return TokenError("invalid_grant", "The redirect URI or the PKCE verifier does not match.");
                }

                return IssueSessionTokens(pending.User, pending.Nonce);

            case "refresh_token" when !string.IsNullOrEmpty(form["scope"]):
                // Microsoft Entra ID: a refresh token is redeemed for an access token to another resource by naming its
                // scope. The refresh token stays valid; the response carries a new one, which the BFF does not need.
                var scope = form["scope"].ToString();
                _scopedRefreshes.Enqueue(scope);
                if (RefuseRefresh || !_refreshTokens.TryGetValue(form["refresh_token"].ToString(), out var owner) || !TryGetApiAudience(scope, out var api))
                {
                    return TokenError("invalid_grant", "The refresh token or the scope is not valid.");
                }

                return Results.Json(new Dictionary<string, object>
                {
                    ["access_token"] = CreateJwt(owner, api, AccessTokenLifetime, new Dictionary<string, object> { ["scp"] = "access_as_user" }),
                    ["token_type"] = "Bearer",
                    ["expires_in"] = (int)AccessTokenLifetime.TotalSeconds,
                    ["scope"] = scope,
                    ["refresh_token"] = WebEncoders.Base64UrlEncode(RandomNumberGenerator.GetBytes(32)),
                });

            case "refresh_token":
                if (RefuseRefresh || !_refreshTokens.TryRemove(form["refresh_token"].ToString(), out var user))
                {
                    return TokenError("invalid_grant", "The refresh token is not valid.");
                }

                Interlocked.Increment(ref _refreshCount);
                return IssueSessionTokens(user, nonce: null);

            case TokenExchangeGrant:
                var exchange = new TokenExchangeRequest(
                    form["subject_token"].ToString(),
                    form["audience"].ToString(),
                    form["scope"].ToString(),
                    form["subject_token_type"].ToString(),
                    form["requested_token_type"].ToString());
                _exchanges.Enqueue(exchange);
                if (!_accessTokens.TryGetValue(exchange.SubjectToken, out var subject)
                    || exchange.SubjectTokenType != AccessTokenType
                    || exchange.RequestedTokenType != AccessTokenType
                    || string.IsNullOrEmpty(exchange.Audience)
                    || exchange.Scope != exchange.Audience)
                {
                    return TokenError("invalid_request", "The token exchange request is not valid.");
                }

                return Results.Json(new Dictionary<string, object>
                {
                    ["access_token"] = CreateJwt(subject, exchange.Audience, AccessTokenLifetime, extra: null),
                    ["issued_token_type"] = AccessTokenType,
                    ["token_type"] = "Bearer",
                    ["expires_in"] = (int)AccessTokenLifetime.TotalSeconds,
                });

            default:
                return TokenError("unsupported_grant_type", "Only authorization_code, refresh_token and token exchange.");
        }
    }

    private async Task<IResult> RevokeAsync(HttpRequest request)
    {
        var form = await request.ReadFormAsync();
        if (form["client_id"] != ClientId || form["client_secret"] != ClientSecret)
        {
            return Results.Json(new Dictionary<string, string> { ["error"] = "invalid_client" }, statusCode: StatusCodes.Status401Unauthorized);
        }

        var token = form["token"].ToString();
        _refreshTokens.TryRemove(token, out _);
        _revoked.Enqueue(token);
        return Results.Ok();
    }

    private IResult IssueSessionTokens(Persona user, string? nonce)
    {
        var accessToken = CreateJwt(user, ClientId, AccessTokenLifetime, extra: null);
        _accessTokens[accessToken] = user;

        var refreshToken = WebEncoders.Base64UrlEncode(RandomNumberGenerator.GetBytes(32));
        _refreshTokens[refreshToken] = user;

        var idClaims = new Dictionary<string, object>
        {
            ["at_hash"] = WebEncoders.Base64UrlEncode(SHA256.HashData(Encoding.ASCII.GetBytes(accessToken))[..16]),
            ["sid"] = $"session-{user.Key}",
        };
        if (nonce is not null)
        {
            idClaims["nonce"] = nonce;
        }

        return Results.Json(new Dictionary<string, object>
        {
            ["access_token"] = accessToken,
            ["token_type"] = "Bearer",
            ["expires_in"] = (int)AccessTokenLifetime.TotalSeconds,
            ["refresh_token"] = refreshToken,
            ["id_token"] = CreateJwt(user, ClientId, TimeSpan.FromMinutes(5), idClaims),
        });
    }

    private string CreateJwt(Persona user, string audience, TimeSpan lifetime, Dictionary<string, object>? extra)
    {
        var now = DateTime.UtcNow;
        var claims = new Dictionary<string, object>
        {
            ["sub"] = user.Subject,
            ["name"] = user.DisplayName,
            ["preferred_username"] = user.Key,
            ["roles"] = new[] { user.Role },
            ["azp"] = ClientId,
            ["jti"] = Guid.NewGuid().ToString("N"),
        };
        foreach (var (name, value) in extra ?? [])
        {
            claims[name] = value;
        }

        return _tokens.CreateToken(new SecurityTokenDescriptor
        {
            Issuer = Issuer,
            Audience = audience,
            IssuedAt = now,
            NotBefore = now.AddSeconds(-5),
            Expires = now + lifetime,
            Claims = claims,
            SigningCredentials = new SigningCredentials(_key, SecurityAlgorithms.RsaSha256),
        });
    }

    private sealed record PendingCode(Persona User, string CodeChallenge, string RedirectUri, string Nonce);

    private sealed record PendingLogin(string CodeChallenge, string RedirectUri, string Nonce, string State, string? Session = null);
}

/// <summary>A token exchange request the provider received.</summary>
/// <param name="SubjectToken">The <c>subject_token</c>.</param>
/// <param name="Audience">The <c>audience</c> parameter.</param>
/// <param name="Scope">The <c>scope</c> parameter.</param>
/// <param name="SubjectTokenType">The <c>subject_token_type</c>.</param>
/// <param name="RequestedTokenType">The <c>requested_token_type</c>.</param>
public sealed record TokenExchangeRequest(string SubjectToken, string Audience, string Scope, string SubjectTokenType, string RequestedTokenType);
