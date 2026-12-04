using System.Collections.Concurrent;
using System.Text.Json;
using CareBridge.Bff;
using CareBridge.Bff.Live;
using Microsoft.AspNetCore.Http.Connections;
using Microsoft.AspNetCore.SignalR;
using Microsoft.AspNetCore.SignalR.Client;
using Microsoft.AspNetCore.TestHost;

namespace Bff.Tests.Infrastructure;

/// <summary>
/// A client of the BFF's live hub (#81) as the SPA connects: the session cookie of a signed-in browser, <c>X-CSRF: 1</c>
/// on the negotiate and long-polling requests, and the BFF's own <c>Origin</c> on a WebSocket upgrade. It records every
/// push it receives.
/// </summary>
public sealed class LiveHubClient : IAsyncDisposable
{
    private readonly ConcurrentQueue<LiveMessage> _received = new();
    private readonly SemaphoreSlim _arrived = new(0);

    private LiveHubClient(HubConnection connection)
    {
        Connection = connection;
        foreach (var method in new[] { LiveMethods.AlertChanged, LiveMethods.NotificationReceived, LiveMethods.TaskChanged })
        {
            connection.On<JsonElement>(method, payload =>
            {
                _received.Enqueue(new LiveMessage(method, payload));
                _arrived.Release();
            });
        }
    }

    /// <summary>Gets the connection.</summary>
    public HubConnection Connection { get; }

    /// <summary>Gets every push received so far, in order.</summary>
    public IReadOnlyList<LiveMessage> Received => [.. _received];

    /// <summary>The <c>name=value</c> of the session cookie that a sign-in's callback set.</summary>
    /// <param name="callback">The response of <c>/signin-oidc</c>.</param>
    /// <returns>The cookie, for a <c>Cookie</c> header.</returns>
    public static string SessionCookie(HttpResponseMessage callback)
    {
        ArgumentNullException.ThrowIfNull(callback);

        var setCookie = callback.Headers.GetValues("Set-Cookie")
            .Single(cookie => cookie.StartsWith("__Host-carebridge-session=", StringComparison.Ordinal));
        return setCookie.Split(';', 2)[0];
    }

    /// <summary>A long-polling client, which sends its headers on every request.</summary>
    /// <param name="server">The BFF's test server.</param>
    /// <param name="baseAddress">The BFF's browser-facing address.</param>
    /// <param name="cookie">The session cookie, or <see langword="null"/> for an anonymous caller.</param>
    /// <param name="csrf">Whether to send <c>X-CSRF: 1</c>.</param>
    /// <returns>The client, not started.</returns>
    public static LiveHubClient LongPolling(TestServer server, Uri baseAddress, string? cookie, bool csrf = true)
    {
        ArgumentNullException.ThrowIfNull(server);

        var connection = new HubConnectionBuilder()
            .WithUrl(new Uri(baseAddress, BffPaths.LiveHub), options =>
            {
                options.Transports = HttpTransportType.LongPolling;
                options.HttpMessageHandlerFactory = _ => server.CreateHandler();
                if (cookie is not null)
                {
                    options.Headers["Cookie"] = cookie;
                }

                if (csrf)
                {
                    options.Headers[BffPaths.CsrfHeader] = BffPaths.CsrfHeaderValue;
                }
            })
            .Build();
        return new LiveHubClient(connection);
    }

    /// <summary>
    /// A WebSocket client: <c>negotiate</c> with <c>X-CSRF: 1</c>, then the upgrade with the cookie and
    /// <paramref name="origin"/> only, as a browser's <c>WebSocket</c> sends it.
    /// </summary>
    /// <param name="server">The BFF's test server.</param>
    /// <param name="baseAddress">The BFF's browser-facing address.</param>
    /// <param name="cookie">The session cookie.</param>
    /// <param name="origin">The <c>Origin</c> of the upgrade, or <see langword="null"/> for none.</param>
    /// <returns>The client, not started.</returns>
    public static LiveHubClient WebSocket(TestServer server, Uri baseAddress, string cookie, string? origin)
    {
        ArgumentNullException.ThrowIfNull(server);

        var connection = new HubConnectionBuilder()
            .WithUrl(new Uri(baseAddress, BffPaths.LiveHub), options =>
            {
                options.Transports = HttpTransportType.WebSockets;
                options.HttpMessageHandlerFactory = _ => server.CreateHandler();
                options.Headers["Cookie"] = cookie;
                options.Headers[BffPaths.CsrfHeader] = BffPaths.CsrfHeaderValue;
                options.WebSocketFactory = async (context, cancellationToken) =>
                {
                    var client = server.CreateWebSocketClient();
                    client.ConfigureRequest = request =>
                    {
                        request.Headers.Cookie = cookie;
                        if (origin is not null)
                        {
                            request.Headers.Origin = origin;
                        }
                    };
                    return await client.ConnectAsync(context.Uri, cancellationToken);
                };
            })
            .Build();
        return new LiveHubClient(connection);
    }

    /// <summary>Starts the connection and returns once the hub has placed it in its groups.</summary>
    /// <remarks>
    /// SignalR completes the handshake, which is all <see cref="HubConnection.StartAsync"/> waits for, before it runs
    /// the hub's <c>OnConnectedAsync</c>: a push sent right after the start could miss a group not joined yet. The hub
    /// reads invocations only after <c>OnConnectedAsync</c> has returned, so the error reply to an invocation of a
    /// method the hub does not have proves that the groups are joined.
    /// </remarks>
    /// <returns>A task.</returns>
    public async Task StartAsync()
    {
        var ct = TestContext.Current.CancellationToken;
        await Connection.StartAsync(ct);
        await Should.ThrowAsync<HubException>(() => Connection.InvokeAsync("AwaitConnected", ct));
    }

    /// <summary>Waits until a push matching <paramref name="predicate"/> has arrived, and returns it.</summary>
    /// <param name="predicate">What to wait for.</param>
    /// <param name="timeout">How long; 10 seconds by default.</param>
    /// <returns>The push.</returns>
    public async Task<LiveMessage> WaitForAsync(Func<LiveMessage, bool> predicate, TimeSpan? timeout = null)
    {
        ArgumentNullException.ThrowIfNull(predicate);

        using var cancellation = CancellationTokenSource.CreateLinkedTokenSource(TestContext.Current.CancellationToken);
        cancellation.CancelAfter(timeout ?? TimeSpan.FromSeconds(10));
        while (true)
        {
            var match = _received.FirstOrDefault(predicate);
            if (match is not null)
            {
                return match;
            }

            try
            {
                await _arrived.WaitAsync(cancellation.Token);
            }
            catch (OperationCanceledException) when (!TestContext.Current.CancellationToken.IsCancellationRequested)
            {
                throw new TimeoutException($"No matching push arrived. Received: {string.Join(", ", Received)}");
            }
        }
    }

    /// <inheritdoc />
    public async ValueTask DisposeAsync()
    {
        await Connection.DisposeAsync();
        _arrived.Dispose();
    }
}

/// <summary>A push the client received.</summary>
/// <param name="Method">The client method.</param>
/// <param name="Payload">The payload, as sent.</param>
public sealed record LiveMessage(string Method, JsonElement Payload)
{
    /// <summary>Reads a string property of the payload, or <see langword="null"/> when it is absent.</summary>
    /// <param name="name">The property's name.</param>
    /// <returns>The value.</returns>
    public string? Get(string name) =>
        Payload.TryGetProperty(name, out var value) ? value.ToString() : null;

    /// <inheritdoc />
    public override string ToString() => $"{Method} {Payload.GetRawText()}";
}
