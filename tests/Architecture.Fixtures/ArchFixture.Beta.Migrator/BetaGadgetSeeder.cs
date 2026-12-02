using ArchFixture.Alpha.Api;
using ArchFixture.Alpha.Domain;

namespace ArchFixture.Beta.Migrator;

/// <summary>A seeder that breaks the Migrator rules on purpose.</summary>
public static class BetaGadgetSeeder
{
    public const int GadgetCount = 3;

    /// <summary>VIOLATION (cross-context): the Migrator calls another context's Api.</summary>
    public static object Seed(AlphaWidget widget) => AlphaWidgetEndpoint.Get(widget);

    /// <summary>Called by ArchFixture.Beta.Api: VIOLATION (an Api depends on its Migrator).</summary>
    public static int CountGadgets() => GadgetCount;
}
