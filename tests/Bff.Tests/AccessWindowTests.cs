using CareBridge.Bff.AccessAudit;
using CareBridge.Bff.Configuration;
using Microsoft.Extensions.Options;
using Microsoft.Extensions.Time.Testing;

namespace Bff.Tests;

/// <summary>The aggregation window of the access audit (#85): one audited read per user and case per window.</summary>
public sealed class AccessWindowTests
{
    private static readonly Guid Reader = Guid.CreateVersion7();
    private static readonly Guid Case = Guid.CreateVersion7();

    [Fact]
    public void TheFirstRead_OpensTheWindow_AndTheNextReadsInsideItAreNotAudited()
    {
        var clock = new FakeTimeProvider();
        var window = Window(clock, TimeSpan.FromMinutes(5));

        window.TryOpen(Reader, Case).ShouldBeTrue();
        clock.Advance(TimeSpan.FromMinutes(4) + TimeSpan.FromSeconds(59));
        window.TryOpen(Reader, Case).ShouldBeFalse();
    }

    [Fact]
    public void AReadAfterTheWindow_IsAuditedAgain_AndOpensTheNextWindow()
    {
        var clock = new FakeTimeProvider();
        var window = Window(clock, TimeSpan.FromMinutes(5));
        window.TryOpen(Reader, Case).ShouldBeTrue();

        clock.Advance(TimeSpan.FromMinutes(5));
        window.TryOpen(Reader, Case).ShouldBeTrue();
        clock.Advance(TimeSpan.FromMinutes(1));
        window.TryOpen(Reader, Case).ShouldBeFalse();
    }

    [Fact]
    public void EachUserAndEachCase_HasItsOwnWindow()
    {
        var window = Window(new FakeTimeProvider(), TimeSpan.FromMinutes(5));
        window.TryOpen(Reader, Case).ShouldBeTrue();

        window.TryOpen(Guid.CreateVersion7(), Case).ShouldBeTrue();
        window.TryOpen(Reader, Guid.CreateVersion7()).ShouldBeTrue();
    }

    [Fact]
    public void AZeroWindow_AuditsEveryRead()
    {
        var window = Window(new FakeTimeProvider(), TimeSpan.Zero);

        window.TryOpen(Reader, Case).ShouldBeTrue();
        window.TryOpen(Reader, Case).ShouldBeTrue();
        window.Count.ShouldBe(0);
    }

    [Fact]
    public async Task ConcurrentReads_OpenTheWindowExactlyOnce()
    {
        var clock = new FakeTimeProvider();
        var window = Window(clock, TimeSpan.FromMinutes(5));
        clock.Advance(TimeSpan.FromMinutes(10));

        using var start = new ManualResetEventSlim();
        var reads = Enumerable.Range(0, 64)
            .Select(_ => Task.Run(() =>
            {
                start.Wait(TestContext.Current.CancellationToken);
                return window.TryOpen(Reader, Case);
            }))
            .ToList();
        start.Set();

        (await Task.WhenAll(reads)).Count(opened => opened).ShouldBe(1);
    }

    [Fact]
    public void TheTable_IsSwept_WhenItGrowsPastItsThreshold_AndNeverSuppressesAReadBecauseItIsFull()
    {
        var clock = new FakeTimeProvider();
        var window = Window(clock, TimeSpan.FromMinutes(5));
        for (var index = 0; index <= AccessWindow.SweepThreshold; index++)
        {
            window.TryOpen(Reader, Guid.CreateVersion7()).ShouldBeTrue();
        }

        // Still open: the sweep forgets them rather than growing without bound, so the next reads are audited again.
        window.Count.ShouldBeLessThanOrEqualTo(AccessWindow.SweepThreshold);

        clock.Advance(TimeSpan.FromMinutes(6));
        window.TryOpen(Reader, Case).ShouldBeTrue();
        window.Count.ShouldBeLessThanOrEqualTo(AccessWindow.SweepThreshold);
    }

    private static AccessWindow Window(TimeProvider clock, TimeSpan length) =>
        new(Options.Create(new BffOptions { AccessAudit = { Window = length } }), clock);
}
