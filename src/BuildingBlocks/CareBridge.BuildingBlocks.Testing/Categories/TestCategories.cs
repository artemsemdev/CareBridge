namespace CareBridge.BuildingBlocks.Testing.Categories;

/// <summary>
/// Trait names and values used to select test suites with <c>dotnet test --filter</c>
/// (docs/testing/how-to-write-tests.md, "Test categories").
/// </summary>
public static class TestCategories
{
    /// <summary>The trait name every category is stored under: <c>--filter "Category=..."</c>.</summary>
    public const string TraitName = "Category";

    /// <summary>
    /// Tests that need Docker (Testcontainers PostgreSQL, the Service Bus emulator or an Aspire AppHost).
    /// Exclude them with <c>dotnet test --filter "Category!=Integration"</c>.
    /// </summary>
    public const string Integration = "Integration";
}
