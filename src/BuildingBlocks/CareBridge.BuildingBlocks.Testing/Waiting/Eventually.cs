using System.Diagnostics;
using System.Globalization;

namespace CareBridge.BuildingBlocks.Testing.Waiting;

/// <summary>
/// Polls a condition until it holds or a timeout expires (test strategy §5.4). Use it only for external systems
/// that offer nothing better, such as a container's state or a read model fed by the Service Bus emulator. For
/// messages handled by Wolverine use tracking sessions; for time-based rules advance a
/// <see cref="Microsoft.Extensions.Time.Testing.FakeTimeProvider"/>. Never use a fixed sleep: it is either too
/// short (flaky) or too long (slow).
/// </summary>
/// <example>
/// <code>
/// var alert = await Eventually.ReturnsAsync(
///     ct => alerts.FindByCaseAsync(caseId, ct),
///     found => found is not null,
///     TimeSpan.FromSeconds(30),
///     because: "the abnormal reading should raise an alert");
/// </code>
/// </example>
public static class Eventually
{
    /// <summary>The time between two checks when none is given.</summary>
    public static readonly TimeSpan DefaultPollInterval = TimeSpan.FromMilliseconds(100);

    /// <summary>Waits until <paramref name="condition"/> returns <see langword="true"/>.</summary>
    /// <param name="condition">The condition. It receives a token that is cancelled at the timeout.</param>
    /// <param name="timeout">The longest time to wait.</param>
    /// <param name="because">What the test is waiting for, shown in the timeout message.</param>
    /// <param name="pollInterval">The time between two checks. Defaults to <see cref="DefaultPollInterval"/>.</param>
    /// <param name="cancellationToken">A cancellation token, usually <c>TestContext.Current.CancellationToken</c>.</param>
    /// <returns>A task that completes when the condition holds.</returns>
    /// <exception cref="EventuallyTimeoutException">The condition did not hold before the timeout.</exception>
    public static async Task UntilAsync(
        Func<CancellationToken, Task<bool>> condition,
        TimeSpan timeout,
        string? because = null,
        TimeSpan? pollInterval = null,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(condition);
        await ReturnsAsync(condition, satisfied => satisfied, timeout, because, pollInterval, cancellationToken)
            .ConfigureAwait(false);
    }

    /// <summary>Polls <paramref name="probe"/> until its value satisfies <paramref name="until"/>, and returns that value.</summary>
    /// <typeparam name="T">The probed value.</typeparam>
    /// <param name="probe">Reads the current value. It receives a token that is cancelled at the timeout.</param>
    /// <param name="until">The condition the value must meet.</param>
    /// <param name="timeout">The longest time to wait.</param>
    /// <param name="because">What the test is waiting for, shown in the timeout message.</param>
    /// <param name="pollInterval">The time between two checks. Defaults to <see cref="DefaultPollInterval"/>.</param>
    /// <param name="cancellationToken">A cancellation token, usually <c>TestContext.Current.CancellationToken</c>.</param>
    /// <returns>The first value that meets the condition.</returns>
    /// <exception cref="EventuallyTimeoutException">No value met the condition before the timeout.</exception>
    public static async Task<T> ReturnsAsync<T>(
        Func<CancellationToken, Task<T>> probe,
        Func<T, bool> until,
        TimeSpan timeout,
        string? because = null,
        TimeSpan? pollInterval = null,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(probe);
        ArgumentNullException.ThrowIfNull(until);
        ArgumentOutOfRangeException.ThrowIfLessThanOrEqual(timeout, TimeSpan.Zero);

        var interval = pollInterval ?? DefaultPollInterval;
        ArgumentOutOfRangeException.ThrowIfLessThanOrEqual(interval, TimeSpan.Zero, nameof(pollInterval));

        using var deadline = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        deadline.CancelAfter(timeout);

        var started = Stopwatch.GetTimestamp();
        var attempts = 0;
        var hasValue = false;
        T last = default!;
        Exception? lastError = null;

        while (true)
        {
            cancellationToken.ThrowIfCancellationRequested();
            attempts++;
            try
            {
                last = await probe(deadline.Token).ConfigureAwait(false);
                hasValue = true;
                lastError = null;
                if (until(last))
                {
                    return last;
                }
            }
            catch (OperationCanceledException) when (deadline.IsCancellationRequested && !cancellationToken.IsCancellationRequested)
            {
                break;
            }
#pragma warning disable CA1031 // A failing probe is retried until the timeout; the last error is reported.
            catch (Exception exception) when (exception is not OperationCanceledException)
#pragma warning restore CA1031
            {
                lastError = exception;
            }

            try
            {
                await Task.Delay(interval, deadline.Token).ConfigureAwait(false);
            }
            catch (OperationCanceledException) when (deadline.IsCancellationRequested && !cancellationToken.IsCancellationRequested)
            {
                break;
            }
        }

        var elapsed = Stopwatch.GetElapsedTime(started);
        var lastSeen = lastError is not null
            ? $"the last attempt threw {lastError.GetType().Name}: {lastError.Message}"
            : hasValue ? $"the last value was {Describe(last)}" : "no attempt completed";
        var message = string.Create(
            CultureInfo.InvariantCulture,
            $"Timed out after {elapsed.TotalSeconds:0.###} s (timeout {timeout.TotalSeconds:0.###} s, {attempts} attempt(s)) "
            + $"waiting for {because ?? "the condition"}; {lastSeen}.");
        throw new EventuallyTimeoutException(message, timeout, attempts, lastError);
    }

    private static string Describe<T>(T value) => value switch
    {
        null => "null",
        string text => $"\"{text}\"",
        _ => Convert.ToString(value, CultureInfo.InvariantCulture) ?? value.GetType().Name,
    };
}

/// <summary>Thrown by <see cref="Eventually"/> when a condition does not hold before the timeout.</summary>
public sealed class EventuallyTimeoutException : TimeoutException
{
    /// <summary>Initializes a new instance of the <see cref="EventuallyTimeoutException"/> class.</summary>
    public EventuallyTimeoutException()
    {
    }

    /// <summary>Initializes a new instance of the <see cref="EventuallyTimeoutException"/> class.</summary>
    /// <param name="message">The message.</param>
    public EventuallyTimeoutException(string message)
        : base(message)
    {
    }

    /// <summary>Initializes a new instance of the <see cref="EventuallyTimeoutException"/> class.</summary>
    /// <param name="message">The message.</param>
    /// <param name="innerException">The last error the probe threw, if any.</param>
    public EventuallyTimeoutException(string message, Exception? innerException)
        : base(message, innerException)
    {
    }

    /// <summary>Initializes a new instance of the <see cref="EventuallyTimeoutException"/> class.</summary>
    /// <param name="message">The message.</param>
    /// <param name="timeout">The timeout that expired.</param>
    /// <param name="attempts">The number of checks made.</param>
    /// <param name="innerException">The last error the probe threw, if any.</param>
    public EventuallyTimeoutException(string message, TimeSpan timeout, int attempts, Exception? innerException)
        : base(message, innerException)
    {
        Timeout = timeout;
        Attempts = attempts;
    }

    /// <summary>Gets the timeout that expired.</summary>
    public TimeSpan Timeout { get; }

    /// <summary>Gets the number of checks made.</summary>
    public int Attempts { get; }
}
