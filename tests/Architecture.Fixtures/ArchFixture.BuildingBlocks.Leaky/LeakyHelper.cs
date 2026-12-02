using ArchFixture.Alpha.Domain;

namespace ArchFixture.BuildingBlocks.Leaky;

/// <summary>VIOLATION (building block depends on a context).</summary>
public static class LeakyHelper
{
    public static string Describe(AlphaWidget widget)
    {
        ArgumentNullException.ThrowIfNull(widget);
        return widget.Name;
    }
}
