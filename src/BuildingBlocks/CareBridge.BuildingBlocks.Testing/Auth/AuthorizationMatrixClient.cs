using System.Net;
using System.Net.Http.Headers;
using System.Text;

namespace CareBridge.BuildingBlocks.Testing.Auth;

/// <summary>
/// Sends the authorization-matrix requests to a service configured with
/// <see cref="TestSecurityWebHostBuilderExtensions.UseCareBridgeTestTokens"/>: one request per endpoint and caller, with a
/// real token from the <see cref="TestTokenIssuer"/> (or none) and the <see cref="AuthorizationProbe"/> header, and checks
/// the status code the real authentication and authorization middleware produce.
/// </summary>
/// <param name="client">A client for the service under test, for example <c>WebApplicationFactory.CreateClient()</c>. Disposed with this object.</param>
/// <param name="issuer">The issuer the service trusts.</param>
/// <param name="audience">The context audience the service accepts.</param>
public sealed class AuthorizationMatrixClient(HttpClient client, TestTokenIssuer issuer, string audience) : IDisposable
{
    /// <inheritdoc />
    public void Dispose() => client.Dispose();

    /// <summary>
    /// Checks one cell of the matrix: a persona whose role grants the endpoint's permission is let through (the probe
    /// answers <c>204</c>, so never <c>401</c> or <c>403</c>); any other persona gets <c>403</c>.
    /// </summary>
    /// <param name="endpoint">The endpoint.</param>
    /// <param name="persona">The persona.</param>
    /// <param name="cancellationToken">A cancellation token.</param>
    /// <returns>A task that completes when the check has passed.</returns>
    /// <exception cref="AuthorizationMatrixException">The service answered differently.</exception>
    public async Task AssertPersonaAsync(MatrixEndpoint endpoint, Persona persona, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(endpoint);
        ArgumentNullException.ThrowIfNull(persona);

        using var response = await SendAsync(endpoint, issuer.CreateToken(persona, audience), cancellationToken);

        if (endpoint.Allows(persona))
        {
            if (!IsAuthorizedByProbe(response))
            {
                throw new AuthorizationMatrixException(
                    $"{endpoint}: {persona.DisplayName} ({persona.Role}) holds {endpoint.Permission} and must be let through, "
                    + $"but got {Describe(response)}.");
            }
        }
        else if (response.StatusCode != HttpStatusCode.Forbidden)
        {
            throw new AuthorizationMatrixException(
                $"{endpoint}: {persona.DisplayName} ({persona.Role}) does not hold {endpoint.Permission} and must get 403, "
                + $"but got {Describe(response)}.");
        }
    }

    /// <summary>
    /// Checks one cell of the machine-client rows (#73): a client whose application role grants the endpoint's permission
    /// is let through with its own client credentials token; on any other endpoint it gets <c>403</c>.
    /// </summary>
    /// <param name="endpoint">The endpoint.</param>
    /// <param name="machineClient">The machine client, which the service under test must trust.</param>
    /// <param name="cancellationToken">A cancellation token.</param>
    /// <returns>A task that completes when the check has passed.</returns>
    /// <exception cref="AuthorizationMatrixException">The service answered differently.</exception>
    public async Task AssertMachineClientAsync(MatrixEndpoint endpoint, MachineClient machineClient, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(endpoint);
        ArgumentNullException.ThrowIfNull(machineClient);

        using var response = await SendAsync(endpoint, issuer.CreateToken(machineClient, audience), cancellationToken);

        if (endpoint.Allows(machineClient))
        {
            if (!IsAuthorizedByProbe(response))
            {
                throw new AuthorizationMatrixException(
                    $"{endpoint}: the machine client {machineClient.ClientId} ({machineClient.Role}) holds {endpoint.Permission} "
                    + $"and must be let through, but got {Describe(response)}.");
            }
        }
        else if (response.StatusCode != HttpStatusCode.Forbidden)
        {
            throw new AuthorizationMatrixException(
                $"{endpoint}: the machine client {machineClient.ClientId} ({machineClient.Role}) does not hold {endpoint.Permission} "
                + $"and must get 403, but got {Describe(response)}.");
        }
    }

    /// <summary>Checks that an anonymous caller gets <c>401</c> with a <c>Bearer</c> challenge.</summary>
    /// <param name="endpoint">The endpoint.</param>
    /// <param name="cancellationToken">A cancellation token.</param>
    /// <returns>A task that completes when the check has passed.</returns>
    /// <exception cref="AuthorizationMatrixException">The service answered differently.</exception>
    public async Task AssertAnonymousIsChallengedAsync(MatrixEndpoint endpoint, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(endpoint);

        using var response = await SendAsync(endpoint, token: null, cancellationToken);
        AssertChallenged(endpoint, response, "an anonymous caller");
    }

    /// <summary>Checks that a token that is wrong in the given way gets <c>401</c>, even for a persona that holds the permission.</summary>
    /// <param name="endpoint">The endpoint.</param>
    /// <param name="kind">What is wrong with the token.</param>
    /// <param name="cancellationToken">A cancellation token.</param>
    /// <returns>A task that completes when the check has passed.</returns>
    /// <exception cref="AuthorizationMatrixException">The service answered differently.</exception>
    public async Task AssertTokenIsRejectedAsync(MatrixEndpoint endpoint, InvalidTokenKind kind, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(endpoint);

        var persona = Personas.All.FirstOrDefault(endpoint.Allows) ?? Personas.Cora;
        using var response = await SendAsync(endpoint, issuer.CreateInvalidToken(kind, persona, audience), cancellationToken);
        AssertChallenged(endpoint, response, $"a token with {kind}");
    }

    /// <summary>
    /// Sends one probe request: a path the route template matches, the bearer token if any, the
    /// <see cref="AuthorizationProbe.RequestHeader"/>, and an empty JSON body for methods that carry one.
    /// </summary>
    /// <param name="endpoint">The endpoint.</param>
    /// <param name="token">The bearer token, or <see langword="null"/> for an anonymous request.</param>
    /// <param name="cancellationToken">A cancellation token.</param>
    /// <returns>The response.</returns>
    public async Task<HttpResponseMessage> SendAsync(MatrixEndpoint endpoint, string? token, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(endpoint);

        var method = endpoint.Method == "*" ? HttpMethod.Get : new HttpMethod(endpoint.Method);
        using var request = new HttpRequestMessage(method, new Uri(RouteTemplates.SamplePath(endpoint.Route), UriKind.Relative));
        request.Headers.Add(AuthorizationProbe.RequestHeader, "1");
        if (token is not null)
        {
            request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", token);
        }

        if (method == HttpMethod.Post || method == HttpMethod.Put || method == HttpMethod.Patch)
        {
            request.Content = new StringContent("{}", Encoding.UTF8, "application/json");
        }

        return await client.SendAsync(request, cancellationToken);
    }

    private static bool IsAuthorizedByProbe(HttpResponseMessage response) =>
        response.StatusCode == HttpStatusCode.NoContent
        && response.Headers.TryGetValues(AuthorizationProbe.ResponseHeader, out var values)
        && values.Contains(AuthorizationProbe.Authorized);

    private static void AssertChallenged(MatrixEndpoint endpoint, HttpResponseMessage response, string caller)
    {
        if (response.StatusCode != HttpStatusCode.Unauthorized)
        {
            throw new AuthorizationMatrixException($"{endpoint}: {caller} must get 401, but got {Describe(response)}.");
        }

        if (!response.Headers.WwwAuthenticate.Any(challenge => challenge.Scheme == "Bearer"))
        {
            throw new AuthorizationMatrixException($"{endpoint}: the 401 for {caller} has no 'WWW-Authenticate: Bearer' challenge.");
        }
    }

    private static string Describe(HttpResponseMessage response) =>
        IsAuthorizedByProbe(response)
            ? "through (authorized)"
            : $"{(int)response.StatusCode} {response.StatusCode}";
}
