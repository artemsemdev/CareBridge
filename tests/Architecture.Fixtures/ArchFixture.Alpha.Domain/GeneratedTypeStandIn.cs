namespace JasperFx.Generated;

/// <summary>
/// Stands in for the type that JasperFx's source generator emits, under this same full name, into every assembly that
/// references Wolverine. ArchFixture.Alpha.Contracts has a copy too: the rules must ignore both, or the Contracts copy
/// would appear to depend on the Domain copy, and the Domain copy on the JasperFx namespace.
/// </summary>
internal static class DiscoveredEventModels
{
    public static Type Self { get; } = typeof(DiscoveredEventModels);
}
