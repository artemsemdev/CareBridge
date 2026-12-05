using System.Net;
using System.Text.RegularExpressions;
using Microsoft.Extensions.Logging;

namespace CareBridge.Bff.Demo;

/// <summary>
/// Plays the browser on the identity provider's side of a demo sign-in (#100): it opens the authorization URL that the
/// BFF's own OIDC handler built (code flow, PKCE S256, state and nonce, pushed when the realm offers PAR), fills in
/// Keycloak's login form with the persona's user name and password, and returns the redirect to the BFF's
/// <c>/signin-oidc</c> callback, with the code and the state, without following it. The browser then follows that
/// redirect itself, so the handler redeems the code exactly as after a typed-in sign-in. The password goes from the
/// BFF to the identity provider only; no token is ever in the answer.
/// </summary>
/// <remarks>
/// It talks only to the identity provider's origin (the authority's scheme, host and port): the authorization URL, every
/// redirect it follows and the form's action must be on it, so a tampered page cannot make the BFF send the password, or
/// any request, elsewhere. Keycloak marks its login-session cookies <c>Secure</c>, which <see cref="CookieContainer"/>
/// does not send over the local realm's plain HTTP, so each sign-in keeps its own cookies in a dictionary. The client
/// follows no redirect by itself and shares no cookie between two sign-ins.
/// </remarks>
internal sealed partial class DemoLoginAgent : IDisposable
{
    private const int MaxSteps = 8;

    private readonly HttpClient _http;
    private readonly ILogger<DemoLoginAgent> _logger;

    public DemoLoginAgent(ILogger<DemoLoginAgent> logger)
    {
        _logger = logger;
#pragma warning disable CA2000 // The HttpClient owns and disposes the handler.
        _http = new HttpClient(
            new SocketsHttpHandler
            {
                AllowAutoRedirect = false,
                UseCookies = false,
                PooledConnectionLifetime = TimeSpan.FromMinutes(5),
            },
            disposeHandler: true)
        {
            Timeout = TimeSpan.FromSeconds(15),
        };
#pragma warning restore CA2000
    }

    /// <summary>
    /// Completes the identity provider's side of a sign-in: from the authorization URL to the redirect to the callback.
    /// </summary>
    /// <param name="authorizationUrl">The authorization URL the OIDC handler's challenge redirected to.</param>
    /// <param name="authority">The identity provider's authority; every request stays on its origin.</param>
    /// <param name="callback">The BFF's sign-in callback, <c>{origin}/signin-oidc</c>.</param>
    /// <param name="userName">The persona's user name.</param>
    /// <param name="password">The persona's password.</param>
    /// <param name="cancellationToken">A cancellation token.</param>
    /// <returns>The callback URL with the code and the state, or <see langword="null"/> if the sign-in did not get there.</returns>
    public async Task<Uri?> SignInAsync(
        Uri authorizationUrl, Uri authority, Uri callback, string userName, string password, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(authorizationUrl);
        ArgumentNullException.ThrowIfNull(authority);
        ArgumentNullException.ThrowIfNull(callback);

        var origin = OriginOf(authority);
        if (!authorizationUrl.IsAbsoluteUri || OriginOf(authorizationUrl) != origin)
        {
            LogRefused(_logger, "the authorization URL is not on the identity provider's origin");
            return null;
        }

        var cookies = new Dictionary<string, string>(StringComparer.Ordinal);
        var current = authorizationUrl;
        var submitted = false;
        var response = await SendAsync(new HttpRequestMessage(HttpMethod.Get, current), cookies, cancellationToken).ConfigureAwait(false);
        try
        {
            for (var step = 0; step < MaxSteps; step++)
            {
                if (IsRedirect(response.StatusCode) && response.Headers.Location is { } location)
                {
                    var target = new Uri(current, location);
                    if (IsCallback(target, callback))
                    {
                        return target;
                    }

                    if (OriginOf(target) != origin)
                    {
                        LogRefused(_logger, "the identity provider redirected to another origin");
                        return null;
                    }

                    response.Dispose();
                    current = target;
                    response = await SendAsync(new HttpRequestMessage(HttpMethod.Get, current), cookies, cancellationToken).ConfigureAwait(false);
                    continue;
                }

                if (response.StatusCode != HttpStatusCode.OK || submitted)
                {
                    // After the submission, a page instead of a redirect is the form again (a wrong password, a locked
                    // account) or a required action the demo cannot complete.
                    LogRefused(_logger, $"the identity provider answered {(int)response.StatusCode} {(submitted ? "to the login form" : "instead of a login form")}");
                    return null;
                }

                var html = await response.Content.ReadAsStringAsync(cancellationToken).ConfigureAwait(false);
                var match = LoginFormAction().Match(html);
                if (!match.Success)
                {
                    LogRefused(_logger, "the identity provider's page has no login form");
                    return null;
                }

                var action = new Uri(current, WebUtility.HtmlDecode(match.Groups["action"].Value));
                if (OriginOf(action) != origin)
                {
                    LogRefused(_logger, "the login form posts to another origin");
                    return null;
                }

                response.Dispose();
                current = action;
                submitted = true;
                using var form = new FormUrlEncodedContent(new Dictionary<string, string>
                {
                    ["username"] = userName,
                    ["password"] = password,
                    ["credentialId"] = string.Empty,
                });
                response = await SendAsync(new HttpRequestMessage(HttpMethod.Post, current) { Content = form }, cookies, cancellationToken).ConfigureAwait(false);
            }

            LogRefused(_logger, "too many redirects");
            return null;
        }
        finally
        {
            response.Dispose();
        }
    }

    /// <inheritdoc />
    public void Dispose() => _http.Dispose();

    private static string OriginOf(Uri uri) => uri.GetLeftPart(UriPartial.Authority).ToUpperInvariant();

    private static bool IsRedirect(HttpStatusCode status) =>
        status is HttpStatusCode.Found or HttpStatusCode.SeeOther or HttpStatusCode.MovedPermanently
            or HttpStatusCode.TemporaryRedirect or HttpStatusCode.PermanentRedirect;

    private static bool IsCallback(Uri target, Uri callback) =>
        string.Equals(target.GetLeftPart(UriPartial.Path), callback.GetLeftPart(UriPartial.Path), StringComparison.OrdinalIgnoreCase);

    private async Task<HttpResponseMessage> SendAsync(
        HttpRequestMessage request, Dictionary<string, string> cookies, CancellationToken cancellationToken)
    {
        using (request)
        {
            if (cookies.Count > 0)
            {
                request.Headers.Add("Cookie", string.Join("; ", cookies.Select(cookie => $"{cookie.Key}={cookie.Value}")));
            }

            var response = await _http.SendAsync(request, cancellationToken).ConfigureAwait(false);
            if (response.Headers.TryGetValues("Set-Cookie", out var setCookies))
            {
                foreach (var nameValue in setCookies.Select(header => header.Split(';', 2)[0].Split('=', 2)))
                {
                    cookies[nameValue[0].Trim()] = nameValue.Length > 1 ? nameValue[1] : string.Empty;
                }
            }

            return response;
        }
    }

    [GeneratedRegex(@"<form[^>]*\bid=""kc-form-login""[^>]*\baction=""(?<action>[^""]+)""", RegexOptions.IgnoreCase)]
    private static partial Regex LoginFormAction();

    [LoggerMessage(EventId = 80, Level = LogLevel.Warning, Message = "A demo sign-in failed: {Reason}.")]
    private static partial void LogRefused(ILogger logger, string reason);
}
