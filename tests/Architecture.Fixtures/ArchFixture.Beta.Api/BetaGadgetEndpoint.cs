using ArchFixture.Alpha.Api;
using ArchFixture.Alpha.Contracts;
using ArchFixture.Beta.Migrator;

namespace ArchFixture.Beta.Api;

/// <summary>An endpoint with forbidden dependencies and one allowed cross-context dependency.</summary>
public static class BetaGadgetEndpoint
{
    /// <summary>VIOLATION (cross-context): calls another context's Api.</summary>
    public static object Forward(Alpha.Domain.AlphaWidget widget) => AlphaWidgetEndpoint.Get(widget);

    /// <summary>VIOLATION (Migrator): the Api depends on its own Migrator.</summary>
    public static int Count() => BetaGadgetSeeder.CountGadgets();

    /// <summary>Allowed: consumes another context's integration event.</summary>
    public static Guid On(AlphaWidgetCreated created)
    {
        ArgumentNullException.ThrowIfNull(created);
        return created.WidgetId;
    }
}
