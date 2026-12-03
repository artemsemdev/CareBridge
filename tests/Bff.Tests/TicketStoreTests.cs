using System.Security.Claims;
using System.Text;
using Bff.Tests.Infrastructure;
using CareBridge.Bff;
using CareBridge.Bff.Persistence;
using CareBridge.Bff.Sessions;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Time.Testing;

namespace Bff.Tests;

/// <summary>
/// The server-side session store (ADR-018 §1): the cookie holds a random key, the row is keyed by its hash, the ticket
/// is encrypted, and the idle and absolute expiries are enforced on read.
/// </summary>
public sealed class TicketStoreTests : IAsyncDisposable
{
    private const string AccessToken = "eyJhbGciOiJSUzI1NiJ9.access.token";

    private readonly FakeTimeProvider _clock = new(new DateTimeOffset(2026, 12, 2, 9, 0, 0, TimeSpan.Zero));
    private readonly ServiceProvider _services;
    private readonly EphemeralDataProtectionProvider _dataProtection = new();

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    public TicketStoreTests()
    {
        var databaseName = $"tickets-{Guid.NewGuid():N}";
        _services = new ServiceCollection()
            .AddDbContext<BffDbContext>(options => options.UseInMemoryDatabase(databaseName))
            .BuildServiceProvider();
    }

    [Fact]
    public async Task Store_KeepsOnlyTheHashOfTheKey_AndAnEncryptedTicket()
    {
        var store = CreateStore();

        var key = await store.StoreAsync(CreateTicket(TimeSpan.FromMinutes(30), TimeSpan.FromHours(8)), Ct);

        var row = await SingleRowAsync();
        row.KeyHash.ShouldBe(DatabaseTicketStore.Hash(key));
        row.KeyHash.ShouldNotBe(key);
        row.Subject.ShouldBe("synthetic-persona-cora");
        Encoding.UTF8.GetString(row.Ticket).ShouldNotMatch(JwtShape.Pattern);
        row.AbsoluteExpiresAt.ShouldBe(_clock.GetUtcNow().AddHours(8));
    }

    [Fact]
    public async Task Retrieve_ReturnsTheTicketWithItsTokens()
    {
        var store = CreateStore();
        var key = await store.StoreAsync(CreateTicket(TimeSpan.FromMinutes(30), TimeSpan.FromHours(8)), Ct);

        var ticket = await store.RetrieveAsync(key, Ct);

        ticket.ShouldNotBeNull();
        ticket.Principal.FindFirst(BffClaimTypes.Subject)?.Value.ShouldBe("synthetic-persona-cora");
        ticket.Properties.GetTokenValue("access_token").ShouldBe(AccessToken);
    }

    [Fact]
    public async Task Retrieve_AfterTheIdleTimeout_ReturnsNothing_AndDeletesTheRow()
    {
        var store = CreateStore();
        var key = await store.StoreAsync(CreateTicket(TimeSpan.FromMinutes(30), TimeSpan.FromHours(8)), Ct);

        _clock.Advance(TimeSpan.FromMinutes(31));

        (await store.RetrieveAsync(key, Ct)).ShouldBeNull();
        (await CountRowsAsync()).ShouldBe(0);
    }

    [Fact]
    public async Task Retrieve_AfterTheAbsoluteLifetime_ReturnsNothing_EvenWhenRenewed()
    {
        var store = CreateStore();
        var key = await store.StoreAsync(CreateTicket(TimeSpan.FromMinutes(30), TimeSpan.FromHours(1)), Ct);

        for (var step = 0; step < 2; step++)
        {
            _clock.Advance(TimeSpan.FromMinutes(25));
            var ticket = (await store.RetrieveAsync(key, Ct)).ShouldNotBeNull();
            ticket.Properties.ExpiresUtc = _clock.GetUtcNow().AddMinutes(30);
            await store.RenewAsync(key, ticket, Ct);
        }

        _clock.Advance(TimeSpan.FromMinutes(25));
        (await store.RetrieveAsync(key, Ct)).ShouldBeNull("75 minutes is past the absolute lifetime of one hour");
    }

    [Fact]
    public async Task Renew_AfterRemove_DoesNotBringTheSessionBack()
    {
        var store = CreateStore();
        var ticket = CreateTicket(TimeSpan.FromMinutes(30), TimeSpan.FromHours(8));
        var key = await store.StoreAsync(ticket, Ct);

        await store.RemoveAsync(key, Ct);
        await store.RenewAsync(key, ticket, Ct);

        (await CountRowsAsync()).ShouldBe(0);
        (await store.RetrieveAsync(key, Ct)).ShouldBeNull();
    }

    [Fact]
    public async Task Retrieve_WithAnotherKeyRing_ReturnsNothing()
    {
        var key = await CreateStore().StoreAsync(CreateTicket(TimeSpan.FromMinutes(30), TimeSpan.FromHours(8)), Ct);

        var otherKeyRing = CreateStore(new EphemeralDataProtectionProvider());

        (await otherKeyRing.RetrieveAsync(key, Ct)).ShouldBeNull();
    }

    [Fact]
    public async Task Retrieve_WithAnUnknownKey_ReturnsNothing()
    {
        (await CreateStore().RetrieveAsync("not-a-session", Ct)).ShouldBeNull();
    }

    /// <inheritdoc />
    public ValueTask DisposeAsync() => _services.DisposeAsync();

    private DatabaseTicketStore CreateStore(IDataProtectionProvider? dataProtection = null) => new(
        _services.GetRequiredService<IServiceScopeFactory>(),
        dataProtection ?? _dataProtection,
        _clock,
        NullLogger<DatabaseTicketStore>.Instance);

    private AuthenticationTicket CreateTicket(TimeSpan idle, TimeSpan absolute)
    {
        var principal = new ClaimsPrincipal(new ClaimsIdentity(
            [new Claim(BffClaimTypes.Subject, "synthetic-persona-cora"), new Claim(BffClaimTypes.SessionId, "sid-1")],
            "test"));
        var properties = new AuthenticationProperties { ExpiresUtc = _clock.GetUtcNow() + idle };
        properties.StoreTokens([new AuthenticationToken { Name = "access_token", Value = AccessToken }]);
        SessionLifetime.SetAbsoluteExpiry(properties, _clock.GetUtcNow() + absolute);
        return new AuthenticationTicket(principal, properties, "Cookies");
    }

    private async Task<UserSession> SingleRowAsync()
    {
        await using var scope = _services.CreateAsyncScope();
        return await scope.ServiceProvider.GetRequiredService<BffDbContext>().UserSessions.SingleAsync(TestContext.Current.CancellationToken);
    }

    private async Task<int> CountRowsAsync()
    {
        await using var scope = _services.CreateAsyncScope();
        return await scope.ServiceProvider.GetRequiredService<BffDbContext>().UserSessions.CountAsync(TestContext.Current.CancellationToken);
    }
}
