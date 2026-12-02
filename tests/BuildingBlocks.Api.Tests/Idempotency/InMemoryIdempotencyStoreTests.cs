using CareBridge.BuildingBlocks.Api.Idempotency;

namespace BuildingBlocks.Api.Tests.Idempotency;

public sealed class InMemoryIdempotencyStoreTests
{
    private static readonly IdempotentResponse Created = new(201, "application/json", "/api/v1/widgets/1", "{}"u8.ToArray());

    private readonly ManualTimeProvider _time = new(new DateTimeOffset(2026, 12, 2, 9, 0, 0, TimeSpan.Zero));

    [Fact]
    public async Task TryReserve_IsExclusiveUntilTheReservationExpires()
    {
        var store = new InMemoryIdempotencyStore(_time);

        (await store.TryReserveAsync("k", "f1", _time.GetUtcNow().AddMinutes(1), CancellationToken.None)).ShouldBeTrue();
        (await store.TryReserveAsync("k", "f2", _time.GetUtcNow().AddMinutes(1), CancellationToken.None)).ShouldBeFalse();
        (await store.GetAsync("k", CancellationToken.None)).ShouldBe(new IdempotencyRecord("f1", Response: null));

        _time.Advance(TimeSpan.FromMinutes(1));

        (await store.GetAsync("k", CancellationToken.None)).ShouldBeNull();
        (await store.TryReserveAsync("k", "f2", _time.GetUtcNow().AddMinutes(1), CancellationToken.None)).ShouldBeTrue();
    }

    [Fact]
    public async Task TryReserve_UnderContention_GrantsExactlyOneReservation()
    {
        var store = new InMemoryIdempotencyStore(_time);

        var results = await Task.WhenAll(Enumerable.Range(0, 64).Select(i =>
            store.TryReserveAsync("contended", $"f{i}", _time.GetUtcNow().AddMinutes(1), CancellationToken.None).AsTask()));

        results.Count(reserved => reserved).ShouldBe(1);
    }

    [Fact]
    public async Task Complete_StoresTheResponseUntilRetentionEnds()
    {
        var store = new InMemoryIdempotencyStore(_time);
        await store.TryReserveAsync("k", "f", _time.GetUtcNow().AddMinutes(1), CancellationToken.None);

        await store.CompleteAsync("k", "f", Created, _time.GetUtcNow().AddHours(24), CancellationToken.None);
        _time.Advance(TimeSpan.FromHours(23));

        (await store.GetAsync("k", CancellationToken.None))!.Response.ShouldBe(Created);
        (await store.TryReserveAsync("k", "f", _time.GetUtcNow().AddMinutes(1), CancellationToken.None)).ShouldBeFalse();

        _time.Advance(TimeSpan.FromHours(1));
        (await store.GetAsync("k", CancellationToken.None)).ShouldBeNull();
    }

    [Fact]
    public async Task Release_FreesTheKey()
    {
        var store = new InMemoryIdempotencyStore(_time);
        await store.TryReserveAsync("k", "f", _time.GetUtcNow().AddMinutes(1), CancellationToken.None);

        await store.ReleaseAsync("k", CancellationToken.None);

        (await store.TryReserveAsync("k", "f", _time.GetUtcNow().AddMinutes(1), CancellationToken.None)).ShouldBeTrue();
    }

    private sealed class ManualTimeProvider(DateTimeOffset start) : TimeProvider
    {
        private DateTimeOffset _now = start;

        public override DateTimeOffset GetUtcNow() => _now;

        public void Advance(TimeSpan by) => _now += by;
    }
}
