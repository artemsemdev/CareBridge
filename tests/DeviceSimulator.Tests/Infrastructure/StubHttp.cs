using System.Net;
using System.Net.Http.Json;

namespace DeviceSimulator.Tests.Infrastructure;

/// <summary>An HTTP handler that answers with a function and records the requests (and their bodies) it received.</summary>
/// <param name="respond">Gives the response to a request.</param>
public sealed class StubHandler(Func<HttpRequestMessage, HttpResponseMessage> respond) : HttpMessageHandler
{
    private readonly List<(HttpRequestMessage Request, string? Body)> _requests = [];
    private readonly Lock _lock = new();

    /// <summary>Gets the requests received so far, with their bodies.</summary>
    public IReadOnlyList<(HttpRequestMessage Request, string? Body)> Requests
    {
        get
        {
            lock (_lock)
            {
                return [.. _requests];
            }
        }
    }

    /// <summary>A JSON response.</summary>
    /// <param name="value">The body.</param>
    /// <param name="status">The status.</param>
    /// <returns>The response.</returns>
    public static HttpResponseMessage Json(object value, HttpStatusCode status = HttpStatusCode.OK) =>
        new(status) { Content = JsonContent.Create(value) };

    /// <inheritdoc />
    protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
    {
        var body = request.Content is null ? null : await request.Content.ReadAsStringAsync(cancellationToken);
        lock (_lock)
        {
            _requests.Add((request, body));
        }

        return respond(request);
    }
}

/// <summary>An <see cref="IHttpClientFactory"/> whose clients all send through one handler.</summary>
/// <param name="handler">The handler.</param>
internal sealed class StubHttpClientFactory(HttpMessageHandler handler) : IHttpClientFactory
{
    /// <inheritdoc />
    public HttpClient CreateClient(string name) => new(handler, disposeHandler: false);
}

/// <summary>
/// A fake OpenID Connect provider for the client credentials grant: a discovery document and a token endpoint that
/// hands out the token <see cref="IssueToken"/> gives when the client id and secret match.
/// </summary>
public sealed class FakeIdentityProvider
{
    /// <summary>The authority.</summary>
    public const string Authority = "http://identity.test/realms/carebridge";

    /// <summary>The token endpoint the discovery document names.</summary>
    public const string TokenEndpoint = Authority + "/protocol/openid-connect/token";

    /// <summary>Initializes a new instance of the <see cref="FakeIdentityProvider"/> class.</summary>
    /// <param name="clientId">The client id it accepts.</param>
    /// <param name="clientSecret">The secret it accepts.</param>
    /// <param name="issueToken">Gives the access token of the next grant.</param>
    /// <param name="expiresIn">The lifetime it announces, in seconds.</param>
    public FakeIdentityProvider(string clientId, string clientSecret, Func<string> issueToken, int expiresIn = 300)
    {
        IssueToken = issueToken;
        Handler = new StubHandler(request =>
        {
            if (request.Method == HttpMethod.Get && request.RequestUri!.AbsoluteUri == Authority + "/.well-known/openid-configuration")
            {
                return StubHandler.Json(new Dictionary<string, string> { ["issuer"] = Authority, ["token_endpoint"] = TokenEndpoint });
            }

            if (request.Method == HttpMethod.Post && request.RequestUri!.AbsoluteUri == TokenEndpoint)
            {
                var form = Form(request);
                if (form.GetValueOrDefault("grant_type") != "client_credentials"
                    || form.GetValueOrDefault("client_id") != clientId
                    || form.GetValueOrDefault("client_secret") != clientSecret)
                {
                    return StubHandler.Json(new Dictionary<string, string> { ["error"] = "unauthorized_client" }, HttpStatusCode.Unauthorized);
                }

                return StubHandler.Json(new Dictionary<string, object>
                {
                    ["access_token"] = IssueToken(),
                    ["token_type"] = "Bearer",
                    ["expires_in"] = expiresIn,
                });
            }

            return new HttpResponseMessage(HttpStatusCode.NotFound);
        });
    }

    /// <summary>Gets or sets what gives the access token of the next grant.</summary>
    public Func<string> IssueToken { get; set; }

    /// <summary>Gets the handler that plays the provider.</summary>
    public StubHandler Handler { get; }

    /// <summary>Gets the number of token requests the provider received.</summary>
    public int TokenRequests => Handler.Requests.Count(request => request.Request.Method == HttpMethod.Post);

    /// <summary>Gets the number of discovery requests the provider received.</summary>
    public int DiscoveryRequests => Handler.Requests.Count(request => request.Request.Method == HttpMethod.Get);

    private static Dictionary<string, string> Form(HttpRequestMessage request)
    {
        var body = request.Content!.ReadAsStringAsync().GetAwaiter().GetResult();
        return body.Split('&', StringSplitOptions.RemoveEmptyEntries)
            .Select(pair => pair.Split('=', 2))
            .ToDictionary(pair => Uri.UnescapeDataString(pair[0]), pair => Uri.UnescapeDataString(pair[1].Replace('+', ' ')), StringComparer.Ordinal);
    }
}
