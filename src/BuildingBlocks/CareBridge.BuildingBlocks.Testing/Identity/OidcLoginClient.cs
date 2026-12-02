using System.Net;
using System.Net.Http.Json;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;
using System.Text.RegularExpressions;

namespace CareBridge.BuildingBlocks.Testing.Identity;

/// <summary>
/// Signs in to the Keycloak realm without a browser: the authorization code flow with PKCE (S256) through Keycloak's
/// real login form, then the code exchange with the client secret, and RFC 8693 token exchange. The realm tests
/// (tests/Identity.Integration.Tests) play the BFF with it; the BFF tests (tests/Bff.Integration.Tests) play the
/// browser on Keycloak's side of the BFF's own login with <see cref="SubmitCredentialsAsync(Uri, string, string, CancellationToken)"/>.
/// </summary>
/// <remarks>
/// Keycloak marks its login-session cookies <c>Secure</c>. Browsers send them to <c>http://localhost</c>, which
/// they treat as a secure context, but <see cref="CookieContainer"/> does not, so the client keeps the cookies
/// itself. One instance is one browser session.
/// </remarks>
public sealed partial class OidcLoginClient : IDisposable
{
    /// <summary>The token type URN of an access token (RFC 8693 §3).</summary>
    public const string AccessTokenType = "urn:ietf:params:oauth:token-type:access_token";

    private readonly Uri _authority;
    private readonly string _clientId;
    private readonly string _clientSecret;
    private readonly Uri _redirectUri;
    private readonly HttpClient _http;
    private readonly Dictionary<string, string> _cookies = new(StringComparer.Ordinal);
    private DiscoveryDocument? _discovery;

    /// <summary>Initializes a new instance of the <see cref="OidcLoginClient"/> class.</summary>
    /// <param name="authority">The realm URL, for example <c>http://localhost:8080/realms/carebridge</c>.</param>
    /// <param name="clientId">The client ID.</param>
    /// <param name="clientSecret">The client secret.</param>
    /// <param name="redirectUri">The registered redirect URI. It is never called.</param>
    public OidcLoginClient(Uri authority, string clientId, string clientSecret, Uri redirectUri)
    {
        _authority = authority;
        _clientId = clientId;
        _clientSecret = clientSecret;
        _redirectUri = redirectUri;
#pragma warning disable CA2000 // The HttpClient owns and disposes the handler.
        _http = new HttpClient(new HttpClientHandler { AllowAutoRedirect = false, UseCookies = false }, disposeHandler: true);
#pragma warning restore CA2000
    }

    /// <summary>Signs in with the authorization code flow and PKCE, and redeems the code.</summary>
    /// <param name="userName">The user name.</param>
    /// <param name="password">The password.</param>
    /// <param name="cancellationToken">A cancellation token.</param>
    /// <returns>The tokens.</returns>
    /// <exception cref="InvalidOperationException">A step of the flow did not answer as expected.</exception>
    public async Task<TokenSet> SignInAsync(string userName, string password, CancellationToken cancellationToken)
    {
        var verifier = Base64Url(RandomNumberGenerator.GetBytes(32));
        var challenge = Base64Url(SHA256.HashData(Encoding.ASCII.GetBytes(verifier)));
        var state = Base64Url(RandomNumberGenerator.GetBytes(16));

        using var response = await SubmitCredentialsAsync(userName, password, challenge, state, cancellationToken).ConfigureAwait(false);
        var location = response.Headers.Location;
        if (response.StatusCode != HttpStatusCode.Found || location is null || !location.ToString().StartsWith(_redirectUri.ToString(), StringComparison.Ordinal))
        {
            throw new InvalidOperationException(
                $"The login form answered {(int)response.StatusCode} instead of redirecting to {_redirectUri} (Location: {location}).");
        }

        var callback = ParseQuery(location.Query);
        if (!callback.TryGetValue("state", out var returnedState) || returnedState != state || !callback.TryGetValue("code", out var code))
        {
            throw new InvalidOperationException($"The redirect carries no code or the wrong state: {location}");
        }

        var discovery = await GetDiscoveryAsync(cancellationToken).ConfigureAwait(false);
        using var tokenResponse = await PostFormAsync(
            discovery.TokenEndpoint,
            new Dictionary<string, string>
            {
                ["grant_type"] = "authorization_code",
                ["code"] = code,
                ["redirect_uri"] = _redirectUri.ToString(),
                ["code_verifier"] = verifier,
                ["client_id"] = _clientId,
                ["client_secret"] = _clientSecret,
            },
            cancellationToken).ConfigureAwait(false);

        return await ReadTokensAsync(tokenResponse, cancellationToken).ConfigureAwait(false);
    }

    /// <summary>
    /// Opens the login form of an authorization request with PKCE and submits the credentials. Returns the answer to
    /// the submission without following it: a redirect to the client on success, the form again on failure.
    /// </summary>
    /// <param name="userName">The user name.</param>
    /// <param name="password">The password.</param>
    /// <param name="codeChallenge">The S256 code challenge.</param>
    /// <param name="state">The state value.</param>
    /// <param name="cancellationToken">A cancellation token.</param>
    /// <returns>The response. The caller disposes it.</returns>
    public async Task<HttpResponseMessage> SubmitCredentialsAsync(
        string userName, string password, string codeChallenge, string state, CancellationToken cancellationToken)
    {
        using var form = await AuthorizeAsync(
            new Dictionary<string, string>
            {
                ["code_challenge"] = codeChallenge,
                ["code_challenge_method"] = "S256",
                ["state"] = state,
            },
            cancellationToken).ConfigureAwait(false);
        return await SubmitLoginFormAsync(form, userName, password, cancellationToken).ConfigureAwait(false);
    }

    /// <summary>
    /// Opens an authorization URL that a relying party built, such as the redirect of the BFF's <c>/bff/login</c>, and
    /// submits the credentials on its login form. Returns the answer to the submission without following it: on
    /// success, a redirect to the relying party's callback with the code and state.
    /// </summary>
    /// <param name="authorizationUrl">The absolute authorization URL.</param>
    /// <param name="userName">The user name.</param>
    /// <param name="password">The password.</param>
    /// <param name="cancellationToken">A cancellation token.</param>
    /// <returns>The response. The caller disposes it.</returns>
    public async Task<HttpResponseMessage> SubmitCredentialsAsync(
        Uri authorizationUrl, string userName, string password, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(authorizationUrl);

        // With a pushed authorization request (PAR, which the BFF's handler uses when the realm offers it), Keycloak
        // first redirects to its own login-actions page; follow such redirects within the realm's origin.
        var form = await SendAsync(new HttpRequestMessage(HttpMethod.Get, authorizationUrl), cancellationToken).ConfigureAwait(false);
        for (var hop = 0; hop < 5 && form.StatusCode is HttpStatusCode.Found or HttpStatusCode.SeeOther
            && form.Headers.Location is { } next
            && new Uri(authorizationUrl, next).GetLeftPart(UriPartial.Authority) == _authority.GetLeftPart(UriPartial.Authority); hop++)
        {
            var target = new Uri(authorizationUrl, next);
            form.Dispose();
            form = await SendAsync(new HttpRequestMessage(HttpMethod.Get, target), cancellationToken).ConfigureAwait(false);
        }

        using (form)
        {
            return await SubmitLoginFormAsync(form, userName, password, cancellationToken).ConfigureAwait(false);
        }
    }

    private async Task<HttpResponseMessage> SubmitLoginFormAsync(
        HttpResponseMessage form, string userName, string password, CancellationToken cancellationToken)
    {
        var html = await form.Content.ReadAsStringAsync(cancellationToken).ConfigureAwait(false);
        var match = LoginFormAction().Match(html);
        if (form.StatusCode != HttpStatusCode.OK || !match.Success)
        {
            throw new InvalidOperationException($"No login form in the authorization response ({(int)form.StatusCode}, Location: {form.Headers.Location}).");
        }

        var action = new Uri(WebUtility.HtmlDecode(match.Groups["action"].Value));
        return await PostFormAsync(
            action,
            new Dictionary<string, string>
            {
                ["username"] = userName,
                ["password"] = password,
                ["credentialId"] = string.Empty,
            },
            cancellationToken).ConfigureAwait(false);
    }

    /// <summary>Sends an authorization request for the code flow with the given extra parameters, without following redirects.</summary>
    /// <param name="parameters">Extra parameters, for example the PKCE challenge.</param>
    /// <param name="cancellationToken">A cancellation token.</param>
    /// <returns>The response. The caller disposes it.</returns>
    public async Task<HttpResponseMessage> AuthorizeAsync(IReadOnlyDictionary<string, string> parameters, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(parameters);

        var discovery = await GetDiscoveryAsync(cancellationToken).ConfigureAwait(false);
        var query = new Dictionary<string, string>
        {
            ["client_id"] = _clientId,
            ["response_type"] = "code",
            ["scope"] = "openid profile email",
            ["redirect_uri"] = _redirectUri.ToString(),
            ["nonce"] = Base64Url(RandomNumberGenerator.GetBytes(16)),
        };
        foreach (var (name, value) in parameters)
        {
            query[name] = value;
        }

        var url = new UriBuilder(discovery.AuthorizationEndpoint) { Query = ToQueryString(query) }.Uri;
        return await SendAsync(new HttpRequestMessage(HttpMethod.Get, url), cancellationToken).ConfigureAwait(false);
    }

    /// <summary>Requests a token with the resource owner password credentials grant, which the realm must refuse.</summary>
    /// <param name="userName">The user name.</param>
    /// <param name="password">The password.</param>
    /// <param name="cancellationToken">A cancellation token.</param>
    /// <returns>The response. The caller disposes it.</returns>
    public async Task<HttpResponseMessage> RequestPasswordGrantAsync(string userName, string password, CancellationToken cancellationToken)
    {
        var discovery = await GetDiscoveryAsync(cancellationToken).ConfigureAwait(false);
        return await PostFormAsync(
            discovery.TokenEndpoint,
            new Dictionary<string, string>
            {
                ["grant_type"] = "password",
                ["username"] = userName,
                ["password"] = password,
                ["scope"] = "openid",
                ["client_id"] = _clientId,
                ["client_secret"] = _clientSecret,
            },
            cancellationToken).ConfigureAwait(false);
    }

    /// <summary>
    /// Exchanges an access token for one that is valid only for <paramref name="audience"/> (Keycloak standard token
    /// exchange, RFC 8693). The audience is requested both as the optional client scope that maps it and as the
    /// <c>audience</c> parameter, which limits the new token to that audience.
    /// </summary>
    /// <param name="subjectToken">The access token to exchange.</param>
    /// <param name="audience">The context audience, for example <c>carebridge-audit</c>.</param>
    /// <param name="cancellationToken">A cancellation token.</param>
    /// <returns>The new access token.</returns>
    public async Task<string> ExchangeAsync(string subjectToken, string audience, CancellationToken cancellationToken)
    {
        var discovery = await GetDiscoveryAsync(cancellationToken).ConfigureAwait(false);
        using var response = await PostFormAsync(
            discovery.TokenEndpoint,
            new Dictionary<string, string>
            {
                ["grant_type"] = "urn:ietf:params:oauth:grant-type:token-exchange",
                ["subject_token"] = subjectToken,
                ["subject_token_type"] = AccessTokenType,
                ["requested_token_type"] = AccessTokenType,
                ["audience"] = audience,
                ["scope"] = audience,
                ["client_id"] = _clientId,
                ["client_secret"] = _clientSecret,
            },
            cancellationToken).ConfigureAwait(false);

        var tokens = await ReadTokensAsync(response, cancellationToken).ConfigureAwait(false);
        return tokens.AccessToken;
    }

    /// <inheritdoc />
    public void Dispose() => _http.Dispose();

    private static string Base64Url(byte[] bytes) =>
        Convert.ToBase64String(bytes).TrimEnd('=').Replace('+', '-').Replace('/', '_');

    private static string ToQueryString(Dictionary<string, string> values) =>
        string.Join('&', values.Select(pair => $"{Uri.EscapeDataString(pair.Key)}={Uri.EscapeDataString(pair.Value)}"));

    private static Dictionary<string, string> ParseQuery(string query) =>
        query.TrimStart('?')
            .Split('&', StringSplitOptions.RemoveEmptyEntries)
            .Select(pair => pair.Split('=', 2))
            .ToDictionary(
                pair => Uri.UnescapeDataString(pair[0]),
                pair => pair.Length > 1 ? Uri.UnescapeDataString(pair[1].Replace('+', ' ')) : string.Empty,
                StringComparer.Ordinal);

    private static async Task<TokenSet> ReadTokensAsync(HttpResponseMessage response, CancellationToken cancellationToken)
    {
        var body = await response.Content.ReadAsStringAsync(cancellationToken).ConfigureAwait(false);
        if (response.StatusCode != HttpStatusCode.OK)
        {
            throw new InvalidOperationException($"The token endpoint answered {(int)response.StatusCode}: {body}");
        }

        return JsonSerializer.Deserialize<TokenSet>(body)
            ?? throw new InvalidOperationException("The token endpoint returned no tokens.");
    }

    private async Task<DiscoveryDocument> GetDiscoveryAsync(CancellationToken cancellationToken)
    {
        if (_discovery is null)
        {
            var url = new Uri(_authority.ToString().TrimEnd('/') + "/.well-known/openid-configuration");
            _discovery = await _http.GetFromJsonAsync<DiscoveryDocument>(url, cancellationToken).ConfigureAwait(false)
                ?? throw new InvalidOperationException("The realm has no discovery document.");
        }

        return _discovery;
    }

    private Task<HttpResponseMessage> PostFormAsync(Uri url, Dictionary<string, string> form, CancellationToken cancellationToken) =>
        SendAsync(new HttpRequestMessage(HttpMethod.Post, url) { Content = new FormUrlEncodedContent(form) }, cancellationToken);

    private async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
    {
        using (request)
        {
            if (_cookies.Count > 0)
            {
                request.Headers.Add("Cookie", string.Join("; ", _cookies.Select(cookie => $"{cookie.Key}={cookie.Value}")));
            }

            var response = await _http.SendAsync(request, cancellationToken).ConfigureAwait(false);
            if (response.Headers.TryGetValues("Set-Cookie", out var setCookies))
            {
                foreach (var nameValue in setCookies.Select(header => header.Split(';', 2)[0].Split('=', 2)))
                {
                    _cookies[nameValue[0]] = nameValue.Length > 1 ? nameValue[1] : string.Empty;
                }
            }

            return response;
        }
    }

    [GeneratedRegex(@"<form[^>]*\bid=""kc-form-login""[^>]*\baction=""(?<action>[^""]+)""", RegexOptions.IgnoreCase)]
    private static partial Regex LoginFormAction();

    private sealed record DiscoveryDocument(
        [property: JsonPropertyName("issuer")] Uri Issuer,
        [property: JsonPropertyName("authorization_endpoint")] Uri AuthorizationEndpoint,
        [property: JsonPropertyName("token_endpoint")] Uri TokenEndpoint);
}

/// <summary>The tokens a token endpoint returned.</summary>
/// <param name="AccessToken">The access token.</param>
/// <param name="IdToken">The ID token, if any.</param>
public sealed record TokenSet(
    [property: JsonPropertyName("access_token")] string AccessToken,
    [property: JsonPropertyName("id_token")] string? IdToken);
