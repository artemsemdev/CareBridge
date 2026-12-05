using CareBridge.SyntheticData.Dataset;

namespace SyntheticData.Tests.Support;

/// <summary>The datasets the tests check: the default one for a fixed day, and a few other days and seeds.</summary>
internal static class Datasets
{
    /// <summary>A fixed day, so a failure reproduces.</summary>
    public static readonly DateOnly Today = new(2026, 12, 5);

    /// <summary>The default dataset for <see cref="Today"/>.</summary>
    public static DemoDataset Default { get; } = DemoDatasetGenerator.Generate(DemoDatasetGenerator.DefaultSeed, Today);

    /// <summary>Gets the default seed and a few others, each on a few days (a month end, a leap day, a year end).</summary>
    public static TheoryData<int, DateOnly> SeedsAndDays { get; } = new()
    {
        { DemoDatasetGenerator.DefaultSeed, Today },
        { DemoDatasetGenerator.DefaultSeed, new DateOnly(2028, 3, 1) },
        { 1, new DateOnly(2026, 12, 31) },
        { 4242, new DateOnly(2027, 1, 1) },
        { int.MaxValue, new DateOnly(2027, 6, 15) },
    };
}
