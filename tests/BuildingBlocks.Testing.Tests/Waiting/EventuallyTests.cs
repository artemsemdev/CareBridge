using System.Diagnostics;
using CareBridge.BuildingBlocks.Testing.Waiting;

namespace BuildingBlocks.Testing.Tests.Waiting;

public sealed class EventuallyTests
{
    private static readonly TimeSpan ShortPoll = TimeSpan.FromMilliseconds(10);

    [Fact]
    public async Task ReturnsAsync_ValueArrivesOnThirdCheck_ReturnsIt()
    {
        var checks = 0;

        var value = await Eventually.ReturnsAsync(
            _ => Task.FromResult(++checks),
            count => count >= 3,
            TimeSpan.FromSeconds(10),
            pollInterval: ShortPoll,
            cancellationToken: TestContext.Current.CancellationToken);

        value.ShouldBe(3);
    }

    [Fact]
    public async Task UntilAsync_ConditionAlreadyTrue_ChecksOnce()
    {
        var checks = 0;

        await Eventually.UntilAsync(
            _ => Task.FromResult(++checks > 0),
            TimeSpan.FromSeconds(10),
            cancellationToken: TestContext.Current.CancellationToken);

        checks.ShouldBe(1);
    }

    [Fact]
    public async Task UntilAsync_ConditionNeverTrue_ThrowsAfterTheTimeout()
    {
        var timeout = TimeSpan.FromMilliseconds(300);
        var stopwatch = Stopwatch.StartNew();

        var exception = await Should.ThrowAsync<EventuallyTimeoutException>(() => Eventually.UntilAsync(
            _ => Task.FromResult(false),
            timeout,
            because: "a condition that never holds",
            pollInterval: TimeSpan.FromMilliseconds(50),
            cancellationToken: TestContext.Current.CancellationToken));

        stopwatch.Stop();
        exception.ShouldSatisfyAllConditions(
            () => stopwatch.Elapsed.ShouldBeGreaterThanOrEqualTo(timeout),
            () => stopwatch.Elapsed.ShouldBeLessThan(TimeSpan.FromSeconds(5)),
            () => exception.Timeout.ShouldBe(timeout),
            () => exception.Attempts.ShouldBeGreaterThan(1),
            () => exception.Message.ShouldContain("a condition that never holds"),
            () => exception.Message.ShouldContain("the last value was False"));
    }

    [Fact]
    public async Task ReturnsAsync_ProbeKeepsThrowing_ReportsTheLastError()
    {
        var exception = await Should.ThrowAsync<EventuallyTimeoutException>(() => Eventually.ReturnsAsync<int>(
            _ => throw new InvalidOperationException("read model not ready"),
            _ => true,
            TimeSpan.FromMilliseconds(100),
            pollInterval: ShortPoll,
            cancellationToken: TestContext.Current.CancellationToken));

        exception.ShouldSatisfyAllConditions(
            () => exception.InnerException.ShouldBeOfType<InvalidOperationException>(),
            () => exception.Message.ShouldContain("read model not ready"));
    }

    [Fact]
    public async Task ReturnsAsync_ProbeHangs_IsCancelledAtTheTimeout()
    {
        var exception = await Should.ThrowAsync<EventuallyTimeoutException>(() => Eventually.ReturnsAsync(
            async ct =>
            {
                await Task.Delay(Timeout.InfiniteTimeSpan, ct);
                return 0;
            },
            _ => true,
            TimeSpan.FromMilliseconds(100),
            cancellationToken: TestContext.Current.CancellationToken));

        exception.Attempts.ShouldBe(1);
    }

    [Fact]
    public async Task UntilAsync_CallerCancels_ThrowsOperationCanceled()
    {
        using var cancellation = new CancellationTokenSource();
        await cancellation.CancelAsync();

        await Should.ThrowAsync<OperationCanceledException>(() => Eventually.UntilAsync(
            _ => Task.FromResult(false),
            TimeSpan.FromSeconds(10),
            cancellationToken: cancellation.Token));
    }

    [Fact]
    public async Task UntilAsync_ZeroTimeout_Throws()
    {
        await Should.ThrowAsync<ArgumentOutOfRangeException>(() => Eventually.UntilAsync(
            _ => Task.FromResult(true),
            TimeSpan.Zero,
            cancellationToken: TestContext.Current.CancellationToken));
    }
}
