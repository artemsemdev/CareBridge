using System.Text.Json.Serialization;
using CareBridge.BuildingBlocks.Testing.Identity;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Hosting.Server;
using Microsoft.AspNetCore.Hosting.Server.Features;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;

namespace Bff.Tests.Infrastructure;

/// <summary>
/// A downstream API on loopback Kestrel that answers every request with what it received: method, path, query,
/// headers, body size and the claims of the bearer token, decoded without validation. It also sets a cookie and
/// stack-revealing headers, which the BFF must not pass to the browser. A request with <see cref="LocationHeader"/>
/// gets <c>201 Created</c> with that value as its <c>Location</c>, as a service answers a create; one with
/// <see cref="StatusHeader"/> gets that status, and one with <see cref="CacheControlHeader"/> that <c>Cache-Control</c>.
/// </summary>
public sealed class EchoApi : IAsyncDisposable
{
    private readonly WebApplication _app;

    /// <summary>The request header whose value the echo API returns as <c>Location</c>, with <c>201</c>.</summary>
    public const string LocationHeader = "X-Echo-Location";

    /// <summary>The request header whose value the echo API answers with as its status code, for example <c>403</c>.</summary>
    public const string StatusHeader = "X-Echo-Status";

    /// <summary>The request header whose value the echo API returns as its own <c>Cache-Control</c>.</summary>
    public const string CacheControlHeader = "X-Echo-Cache-Control";

    private EchoApi(WebApplication app) => _app = app;

    /// <summary>Gets the base address, <c>http://127.0.0.1:{port}</c>.</summary>
    public Uri Address { get; private set; } = null!;

    /// <summary>Starts an echo API on a free loopback port.</summary>
    /// <returns>The running API.</returns>
    public static async Task<EchoApi> StartAsync()
    {
        var builder = WebApplication.CreateSlimBuilder();
        builder.WebHost.UseKestrel(kestrel => kestrel.Limits.MaxRequestBodySize = null).UseUrls("http://127.0.0.1:0");
        builder.Logging.ClearProviders();

        var echo = new EchoApi(builder.Build());
        echo._app.Run(EchoAsync);
        await echo._app.StartAsync();

        var address = echo._app.Services.GetRequiredService<IServer>().Features.Get<IServerAddressesFeature>()!.Addresses.First();
        echo.Address = new Uri(address);
        return echo;
    }

    /// <inheritdoc />
    public ValueTask DisposeAsync() => _app.DisposeAsync();

    private static async Task EchoAsync(HttpContext context)
    {
        var request = context.Request;
        long bodyLength = 0;
        var buffer = new byte[8192];
        int read;
        while ((read = await request.Body.ReadAsync(buffer, context.RequestAborted)) > 0)
        {
            bodyLength += read;
        }

        string? audience = null;
        string? subject = null;
        var authorization = request.Headers.Authorization.ToString();
        if (authorization.StartsWith("Bearer ", StringComparison.Ordinal))
        {
            var claims = JwtClaims.Parse(authorization["Bearer ".Length..]);
            audience = string.Join(' ', claims.GetStrings("aud"));
            subject = claims.GetString("sub");
        }

        context.Response.Headers.SetCookie = "downstream-session=leak; Path=/";
        context.Response.Headers.Server = "echo-server";
        context.Response.Headers["X-Powered-By"] = "echo";
        context.Response.Headers["X-Downstream"] = "kept";
        if (request.Headers.TryGetValue(LocationHeader, out var location))
        {
            context.Response.StatusCode = StatusCodes.Status201Created;
            context.Response.Headers.Location = location;
        }

        if (request.Headers.TryGetValue(CacheControlHeader, out var cacheControl))
        {
            context.Response.Headers.CacheControl = cacheControl;
        }

        if (request.Headers.TryGetValue(StatusHeader, out var status) && int.TryParse(status, out var code))
        {
            context.Response.StatusCode = code;
        }

        await context.Response.WriteAsJsonAsync(new EchoResponse(
            request.Method,
            request.Path.Value ?? string.Empty,
            request.QueryString.Value ?? string.Empty,
            request.Headers.ToDictionary(header => header.Key, header => header.Value.ToString(), StringComparer.OrdinalIgnoreCase),
            bodyLength,
            audience,
            subject));
    }
}

/// <summary>What the echo API received.</summary>
/// <param name="Method">The method.</param>
/// <param name="Path">The path.</param>
/// <param name="Query">The query string, with the leading <c>?</c>.</param>
/// <param name="Headers">The request headers.</param>
/// <param name="BodyLength">The body size in bytes.</param>
/// <param name="Audience">The <c>aud</c> claim of the bearer token, if any.</param>
/// <param name="Subject">The <c>sub</c> claim of the bearer token, if any.</param>
public sealed record EchoResponse(
    [property: JsonPropertyName("method")] string Method,
    [property: JsonPropertyName("path")] string Path,
    [property: JsonPropertyName("query")] string Query,
    [property: JsonPropertyName("headers")] Dictionary<string, string> Headers,
    [property: JsonPropertyName("bodyLength")] long BodyLength,
    [property: JsonPropertyName("audience")] string? Audience,
    [property: JsonPropertyName("subject")] string? Subject)
{
    /// <summary>Gets a request header, ignoring case.</summary>
    /// <param name="name">The header name.</param>
    /// <returns>The value, or <see langword="null"/>.</returns>
    public string? Header(string name) =>
        Headers.FirstOrDefault(header => string.Equals(header.Key, name, StringComparison.OrdinalIgnoreCase)).Value;
}
