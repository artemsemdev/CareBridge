using Notifications.Domain.Common;

namespace Notifications.Domain.Delivery;

/// <summary>
/// When a failed e-mail is tried again: one delay per retry, after the first attempt. An e-mail is attempted at most
/// <see cref="MaxAttempts"/> times; after the last failure it is <see cref="DeliveryStatus.Failed"/>.
/// </summary>
public sealed class EmailRetrySchedule
{
    /// <summary>The most retries a schedule may have.</summary>
    public const int MaxRetries = 10;

    private EmailRetrySchedule(IReadOnlyList<TimeSpan> delays)
    {
        Delays = delays;
    }

    /// <summary>Gets the delay before each retry, in order.</summary>
    public IReadOnlyList<TimeSpan> Delays { get; }

    /// <summary>Gets how often an e-mail is attempted at most: the first attempt and one per delay.</summary>
    public int MaxAttempts => Delays.Count + 1;

    /// <summary>Creates a schedule: 0 to <see cref="MaxRetries"/> delays, each from 1 second to 1 day.</summary>
    /// <param name="delays">The delays.</param>
    /// <returns>The schedule, or a validation failure on <c>retryDelays</c>.</returns>
    public static Result<EmailRetrySchedule> Create(IEnumerable<TimeSpan> delays)
    {
        ArgumentNullException.ThrowIfNull(delays);

        TimeSpan[] list = [.. delays];
        if (list.Length > MaxRetries || list.Any(delay => delay < TimeSpan.FromSeconds(1) || delay > TimeSpan.FromDays(1)))
        {
            return new DomainError.ValidationFailed("retryDelays", $"There may be at most {MaxRetries} retry delays, each from 00:00:01 to 1.00:00:00.");
        }

        return new EmailRetrySchedule(list);
    }

    /// <summary>Gets when to try again after a failed attempt, or <see langword="null"/> when that was the last one.</summary>
    /// <param name="failedAttempts">How many attempts have failed, the one just now included; at least 1.</param>
    /// <param name="now">When the last attempt failed.</param>
    /// <returns>The time of the next attempt, or <see langword="null"/>.</returns>
    public DateTimeOffset? NextAttemptAt(int failedAttempts, DateTimeOffset now)
    {
        ArgumentOutOfRangeException.ThrowIfLessThan(failedAttempts, 1);
        return failedAttempts <= Delays.Count ? now + Delays[failedAttempts - 1] : null;
    }
}
