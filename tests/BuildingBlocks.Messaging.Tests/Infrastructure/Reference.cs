namespace BuildingBlocks.Messaging.Tests.Infrastructure;

/// <summary>Unique synthetic intake references.</summary>
internal static class Reference
{
    /// <summary>Creates a reference that starts with <paramref name="prefix"/>.</summary>
    /// <param name="prefix">The prefix, for example a handler's poison prefix.</param>
    /// <returns>A unique reference of at most 64 characters.</returns>
    public static string New(string prefix) => $"{prefix}-{Guid.NewGuid():N}";
}
