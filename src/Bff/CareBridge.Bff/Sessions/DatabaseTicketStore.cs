using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using CareBridge.Bff.Persistence;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Authentication.Cookies;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.AspNetCore.Http;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;

namespace CareBridge.Bff.Sessions;

/// <summary>
/// The cookie handler's server-side session store (ADR-018 §1) over <see cref="BffDbContext"/>. The cookie holds only
/// the random session key; the ticket, with the access, refresh and ID tokens, stays here, encrypted with Data
/// Protection. Removing the row ends the session at once, whatever copies of the cookie exist.
/// </summary>
/// <remarks>
/// A singleton, as the cookie options require; each call opens its own <see cref="BffDbContext"/> scope.
/// </remarks>
internal sealed partial class DatabaseTicketStore(
    IServiceScopeFactory scopeFactory,
    IDataProtectionProvider dataProtection,
    TimeProvider timeProvider,
    ILogger<DatabaseTicketStore> logger) : ITicketStore
{
    private const string ProtectorPurpose = "CareBridge.Bff.Sessions.Ticket.v1";

    private readonly IDataProtector _protector = dataProtection.CreateProtector(ProtectorPurpose);

    /// <inheritdoc />
    public Task<string> StoreAsync(AuthenticationTicket ticket) => StoreAsync(ticket, CancellationToken.None);

    /// <inheritdoc />
    public Task<string> StoreAsync(AuthenticationTicket ticket, CancellationToken cancellationToken) =>
        StoreAsync(ticket, httpContext: null!, cancellationToken);

    /// <inheritdoc />
    public async Task<string> StoreAsync(AuthenticationTicket ticket, HttpContext httpContext, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(ticket);

        var key = Convert.ToBase64String(RandomNumberGenerator.GetBytes(32));
        var now = timeProvider.GetUtcNow();

        await using var scope = scopeFactory.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<BffDbContext>();
        db.UserSessions.Add(new UserSession
        {
            KeyHash = Hash(key),
            Subject = ticket.Principal.FindFirst(BffClaimTypes.Subject)?.Value,
            SessionId = ticket.Principal.FindFirst(BffClaimTypes.SessionId)?.Value,
            Ticket = Protect(ticket),
            CreatedAt = now,
            RenewedAt = now,
            ExpiresAt = ticket.Properties.ExpiresUtc ?? now,
            AbsoluteExpiresAt = SessionLifetime.GetAbsoluteExpiry(ticket.Properties) ?? ticket.Properties.ExpiresUtc ?? now,
        });
        await db.SaveChangesAsync(cancellationToken).ConfigureAwait(false);

        LogSessionCreated(logger);
        return key;
    }

    /// <inheritdoc />
    public Task RenewAsync(string key, AuthenticationTicket ticket) => RenewAsync(key, ticket, CancellationToken.None);

    /// <inheritdoc />
    public Task RenewAsync(string key, AuthenticationTicket ticket, CancellationToken cancellationToken) =>
        RenewAsync(key, ticket, httpContext: null!, cancellationToken);

    /// <inheritdoc />
    public async Task RenewAsync(string key, AuthenticationTicket ticket, HttpContext httpContext, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(ticket);

        await using var scope = scopeFactory.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<BffDbContext>();
        var session = await db.UserSessions.FindAsync([Hash(key)], cancellationToken).ConfigureAwait(false);

        // A renewal never brings back a session that a logout or the expiry clean-up has removed in the meantime.
        if (session is null)
        {
            return;
        }

        session.Ticket = Protect(ticket);
        session.RenewedAt = timeProvider.GetUtcNow();
        session.ExpiresAt = ticket.Properties.ExpiresUtc ?? session.ExpiresAt;
        await db.SaveChangesAsync(cancellationToken).ConfigureAwait(false);
    }

    /// <inheritdoc />
    public Task<AuthenticationTicket?> RetrieveAsync(string key) => RetrieveAsync(key, CancellationToken.None);

    /// <inheritdoc />
    public Task<AuthenticationTicket?> RetrieveAsync(string key, CancellationToken cancellationToken) =>
        RetrieveAsync(key, httpContext: null!, cancellationToken);

    /// <inheritdoc />
    public async Task<AuthenticationTicket?> RetrieveAsync(string key, HttpContext httpContext, CancellationToken cancellationToken)
    {
        await using var scope = scopeFactory.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<BffDbContext>();
        var session = await db.UserSessions.FindAsync([Hash(key)], cancellationToken).ConfigureAwait(false);
        if (session is null)
        {
            return null;
        }

        var now = timeProvider.GetUtcNow();
        if (session.ExpiresAt <= now || session.AbsoluteExpiresAt <= now)
        {
            db.UserSessions.Remove(session);
            await db.SaveChangesAsync(cancellationToken).ConfigureAwait(false);
            LogSessionExpired(logger);
            return null;
        }

        try
        {
            return TicketSerializer.Default.Deserialize(_protector.Unprotect(session.Ticket));
        }
        catch (CryptographicException exception)
        {
            // The key that protected the ticket is gone (a lost key ring): the session cannot be used.
            LogTicketUnreadable(logger, exception);
            return null;
        }
    }

    /// <inheritdoc />
    public Task RemoveAsync(string key) => RemoveAsync(key, CancellationToken.None);

    /// <inheritdoc />
    public Task RemoveAsync(string key, CancellationToken cancellationToken) =>
        RemoveAsync(key, httpContext: null!, cancellationToken);

    /// <inheritdoc />
    public async Task RemoveAsync(string key, HttpContext httpContext, CancellationToken cancellationToken)
    {
        await using var scope = scopeFactory.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<BffDbContext>();
        var session = await db.UserSessions.FindAsync([Hash(key)], cancellationToken).ConfigureAwait(false);
        if (session is null)
        {
            return;
        }

        db.UserSessions.Remove(session);
        await db.SaveChangesAsync(cancellationToken).ConfigureAwait(false);
        LogSessionRemoved(logger);
    }

    /// <summary>Returns the lower-case hexadecimal SHA-256 of a session key: the row's primary key.</summary>
    /// <param name="key">The session key.</param>
    /// <returns>64 hexadecimal digits.</returns>
    internal static string Hash(string key) =>
        Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(key)));

    private byte[] Protect(AuthenticationTicket ticket) => _protector.Protect(TicketSerializer.Default.Serialize(ticket));

    [LoggerMessage(EventId = 1, Level = LogLevel.Information, Message = "Created a BFF session.")]
    private static partial void LogSessionCreated(ILogger logger);

    [LoggerMessage(EventId = 2, Level = LogLevel.Information, Message = "Removed a BFF session.")]
    private static partial void LogSessionRemoved(ILogger logger);

    [LoggerMessage(EventId = 3, Level = LogLevel.Information, Message = "A BFF session expired.")]
    private static partial void LogSessionExpired(ILogger logger);

    [LoggerMessage(EventId = 4, Level = LogLevel.Warning, Message = "A BFF session ticket could not be decrypted; the session is treated as ended.")]
    private static partial void LogTicketUnreadable(ILogger logger, Exception exception);
}

/// <summary>The lifetime rules of a session that the cookie handler does not enforce on its own.</summary>
internal static class SessionLifetime
{
    /// <summary>
    /// The authentication property that holds the absolute expiry. The cookie handler resets <c>IssuedUtc</c> on every
    /// sliding renewal, so the absolute lifetime needs its own timestamp, set once at sign-in.
    /// </summary>
    public const string AbsoluteExpiryItem = ".carebridge.absolute_expires";

    public static DateTimeOffset? GetAbsoluteExpiry(AuthenticationProperties properties) =>
        properties.Items.TryGetValue(AbsoluteExpiryItem, out var value)
        && DateTimeOffset.TryParse(value, CultureInfo.InvariantCulture, DateTimeStyles.RoundtripKind, out var expiry)
            ? expiry
            : null;

    public static void SetAbsoluteExpiry(AuthenticationProperties properties, DateTimeOffset expiry) =>
        properties.Items[AbsoluteExpiryItem] = expiry.ToString("o", CultureInfo.InvariantCulture);
}
