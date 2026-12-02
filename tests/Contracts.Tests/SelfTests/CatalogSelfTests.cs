namespace Contracts.Tests.SelfTests;

/// <summary>
/// Proves that the catalog reports every invalid contract identity in ContractFixture.Current, the check behind
/// <see cref="EventContractTests.Events_DeclareAValidAndUniqueWireIdentity"/>.
/// </summary>
public sealed class CatalogSelfTests
{
    [Theory]
    [InlineData("ContractFixture.Current.UnlabelledEvent", "has no [IntegrationEvent(")]
    [InlineData("ContractFixture.Current.BadlyNamedEvent", "does not follow carebridge.<context>.<event>")]
    [InlineData("ContractFixture.Current.ZeroVersionEvent", "versions start at 1")]
    [InlineData("ContractFixture.Current.DuplicateSecond", "both declare carebridge.fixture.duplicate.v1")]
    [InlineData("ContractFixture.Current.HiddenEvent", "is not public")]
    public void Problems_InvalidIdentity_IsReported(string typeName, string problem)
    {
        var problems = FixtureCatalogs.Current.Problems;

        problems.ShouldContain(text => text.Contains(typeName, StringComparison.Ordinal) && text.Contains(problem, StringComparison.Ordinal));
    }

    [Fact]
    public void Events_RenamedClrType_KeepsItsWireIdentity()
    {
        var descriptor = FixtureCatalogs.Current.Find("carebridge.fixture.unchanged.v1");

        descriptor.ClrType.ShouldBe(typeof(ContractFixture.Current.CourierAllocated));
    }
}
