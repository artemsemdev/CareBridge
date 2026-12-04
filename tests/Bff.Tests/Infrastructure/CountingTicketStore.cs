using CareBridge.Bff.Sessions;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Authentication.Cookies;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;

namespace Bff.Tests.Infrastructure;

/// <summary>
/// The BFF's real <see cref="DatabaseTicketStore"/>, counting how often the cookie handler reads a session: each read is
/// a database round trip, and a connection from the BFF's pool.
/// </summary>
public sealed class CountingTicketStore : ITicketStore
{
    private readonly ITicketStore _inner;
    private int _retrievals;

    private CountingTicketStore(ITicketStore inner) => _inner = inner;

    /// <summary>Gets the number of session reads since the last <see cref="Reset"/>.</summary>
    public int Retrievals => Volatile.Read(ref _retrievals);

    /// <summary>Replaces the BFF's <see cref="ITicketStore"/> with a counting wrapper of the real one.</summary>
    /// <param name="services">The BFF's services.</param>
    public static void Register(IServiceCollection services)
    {
        services.TryAddSingleton<DatabaseTicketStore>();
        services.AddSingleton(provider => new CountingTicketStore(provider.GetRequiredService<DatabaseTicketStore>()));
        services.Replace(ServiceDescriptor.Singleton<ITicketStore>(provider => provider.GetRequiredService<CountingTicketStore>()));
    }

    /// <summary>Starts counting from zero.</summary>
    public void Reset() => Interlocked.Exchange(ref _retrievals, 0);

    /// <inheritdoc />
    public Task<string> StoreAsync(AuthenticationTicket ticket) => _inner.StoreAsync(ticket);

    /// <inheritdoc />
    public Task<string> StoreAsync(AuthenticationTicket ticket, CancellationToken cancellationToken) =>
        _inner.StoreAsync(ticket, cancellationToken);

    /// <inheritdoc />
    public Task<string> StoreAsync(AuthenticationTicket ticket, HttpContext httpContext, CancellationToken cancellationToken) =>
        _inner.StoreAsync(ticket, httpContext, cancellationToken);

    /// <inheritdoc />
    public Task RenewAsync(string key, AuthenticationTicket ticket) => _inner.RenewAsync(key, ticket);

    /// <inheritdoc />
    public Task RenewAsync(string key, AuthenticationTicket ticket, CancellationToken cancellationToken) =>
        _inner.RenewAsync(key, ticket, cancellationToken);

    /// <inheritdoc />
    public Task RenewAsync(string key, AuthenticationTicket ticket, HttpContext httpContext, CancellationToken cancellationToken) =>
        _inner.RenewAsync(key, ticket, httpContext, cancellationToken);

    /// <inheritdoc />
    public Task<AuthenticationTicket?> RetrieveAsync(string key)
    {
        Interlocked.Increment(ref _retrievals);
        return _inner.RetrieveAsync(key);
    }

    /// <inheritdoc />
    public Task<AuthenticationTicket?> RetrieveAsync(string key, CancellationToken cancellationToken)
    {
        Interlocked.Increment(ref _retrievals);
        return _inner.RetrieveAsync(key, cancellationToken);
    }

    /// <inheritdoc />
    public Task<AuthenticationTicket?> RetrieveAsync(string key, HttpContext httpContext, CancellationToken cancellationToken)
    {
        Interlocked.Increment(ref _retrievals);
        return _inner.RetrieveAsync(key, httpContext, cancellationToken);
    }

    /// <inheritdoc />
    public Task RemoveAsync(string key) => _inner.RemoveAsync(key);

    /// <inheritdoc />
    public Task RemoveAsync(string key, CancellationToken cancellationToken) => _inner.RemoveAsync(key, cancellationToken);

    /// <inheritdoc />
    public Task RemoveAsync(string key, HttpContext httpContext, CancellationToken cancellationToken) =>
        _inner.RemoveAsync(key, httpContext, cancellationToken);
}
