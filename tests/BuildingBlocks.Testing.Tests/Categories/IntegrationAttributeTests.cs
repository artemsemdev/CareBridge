using CareBridge.BuildingBlocks.Testing.Categories;

namespace BuildingBlocks.Testing.Tests.Categories;

public sealed class IntegrationAttributeTests
{
    [Fact]
    public void IntegrationFact_Always_CarriesTheIntegrationCategory()
    {
        var attribute = new IntegrationFactAttribute();

        attribute.GetTraits().ShouldBe([new KeyValuePair<string, string>("Category", "Integration")]);
    }

    [Fact]
    public void IntegrationTheory_Always_CarriesTheIntegrationCategory()
    {
        var attribute = new IntegrationTheoryAttribute();

        attribute.GetTraits().ShouldBe([new KeyValuePair<string, string>("Category", "Integration")]);
    }

    [Fact]
    public void IntegrationFact_Always_SkipsUnlessDockerShouldRun()
    {
        var attribute = new IntegrationFactAttribute();

        attribute.ShouldSatisfyAllConditions(
            () => attribute.SkipType.ShouldBe(typeof(DockerAvailability)),
            () => attribute.SkipUnless.ShouldBe(nameof(DockerAvailability.ShouldRun)),
            () => attribute.Skip.ShouldBe(DockerAvailability.SkipReason));
    }
}
