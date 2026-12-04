namespace Insights.Domain.Projections;

/// <summary>
/// The merge operators of the projections. Each one is commutative, associative and idempotent (a semilattice join), so
/// merging the facts about one thing in any order, with any duplicates, gives the same row: that is what makes the
/// projections independent of delivery order (the outbox orders nothing across topics) and of redeliveries, and what
/// lets a rebuild reproduce them exactly.
/// </summary>
public static class Join
{
    /// <summary>The earlier of two optional instants; a missing one never wins.</summary>
    /// <param name="left">One instant.</param>
    /// <param name="right">The other.</param>
    /// <returns>The earliest known instant, or <see langword="null"/>.</returns>
    public static DateTimeOffset? Earliest(DateTimeOffset? left, DateTimeOffset? right) =>
        left is { } l && right is { } r ? (l <= r ? l : r) : left ?? right;

    /// <summary>The later of two optional instants; a missing one never wins.</summary>
    /// <param name="left">One instant.</param>
    /// <param name="right">The other.</param>
    /// <returns>The latest known instant, or <see langword="null"/>.</returns>
    public static DateTimeOffset? Latest(DateTimeOffset? left, DateTimeOffset? right) =>
        left is { } l && right is { } r ? (l >= r ? l : r) : left ?? right;

    /// <summary>The known one of two optional values; when both are known, the greater, so the choice never depends on order.</summary>
    /// <typeparam name="T">A comparable value type.</typeparam>
    /// <param name="left">One value.</param>
    /// <param name="right">The other.</param>
    /// <returns>The value, or <see langword="null"/> when neither is known.</returns>
    public static T? Known<T>(T? left, T? right)
        where T : struct, IComparable<T> =>
        left is { } l && right is { } r ? (l.CompareTo(r) >= 0 ? l : r) : left ?? right;

    /// <summary>The known one of two optional strings; when both are known, the ordinally greater.</summary>
    /// <param name="left">One value.</param>
    /// <param name="right">The other.</param>
    /// <returns>The value, or <see langword="null"/> when neither is known.</returns>
    public static string? Known(string? left, string? right) =>
        left is not null && right is not null ? (string.CompareOrdinal(left, right) >= 0 ? left : right) : left ?? right;

    /// <summary>The known one of two optional enum values; when both are known, the later member.</summary>
    /// <typeparam name="TEnum">The enum.</typeparam>
    /// <param name="left">One value.</param>
    /// <param name="right">The other.</param>
    /// <returns>The value, or <see langword="null"/> when neither is known.</returns>
    public static TEnum? KnownMember<TEnum>(TEnum? left, TEnum? right)
        where TEnum : struct, Enum =>
        left is { } l && right is { } r ? (Comparer<TEnum>.Default.Compare(l, r) >= 0 ? l : r) : left ?? right;

    /// <summary>
    /// A last-writer-wins register: the value stamped with the later instant. At the same instant the later enum member
    /// wins, so the result never depends on the order the two facts arrived in.
    /// </summary>
    /// <typeparam name="TEnum">The register's value.</typeparam>
    /// <param name="left">One stamped value; the value is <see langword="null"/> when not known.</param>
    /// <param name="right">The other.</param>
    /// <returns>The winning stamped value.</returns>
    public static (TEnum? Value, DateTimeOffset? At) LastWriterWins<TEnum>((TEnum? Value, DateTimeOffset? At) left, (TEnum? Value, DateTimeOffset? At) right)
        where TEnum : struct, Enum
    {
        if (left.Value is not { } l || left.At is not { } leftAt)
        {
            return right.Value is null ? left : right;
        }

        if (right.Value is not { } r || right.At is not { } rightAt)
        {
            return left;
        }

        var byTime = leftAt.CompareTo(rightAt);
        return byTime > 0 || (byTime == 0 && Comparer<TEnum>.Default.Compare(l, r) >= 0) ? left : right;
    }
}
