using System.Text.Json;
using CareBridge.BuildingBlocks.Api.Errors;

namespace BuildingBlocks.Api.Tests.Errors;

public sealed class ProblemDetailsEnricherTests
{
    [Theory]
    [InlineData("Title", "title")]
    [InlineData("Customer.ShippingAddress.Street", "customer.shippingAddress.street")]
    [InlineData("OrderItems[0].Description", "orderItems[0].description")]
    [InlineData("Idempotency-Key", "Idempotency-Key")]
    [InlineData("cursor", "cursor")]
    public void ApplyNamingPolicy_ConvertsMemberPathsToJsonNames(string key, string expected)
    {
        var errors = new Dictionary<string, string[]>(StringComparer.Ordinal) { [key] = ["message"] };

        ProblemDetailsEnricher.ApplyNamingPolicy(errors, JsonNamingPolicy.CamelCase);

        errors.Keys.ShouldBe([expected]);
    }

    [Fact]
    public void ApplyNamingPolicy_MergesKeysThatConvertToTheSameName()
    {
        var errors = new Dictionary<string, string[]>(StringComparer.Ordinal) { ["Name"] = ["a"], ["name"] = ["b"] };

        ProblemDetailsEnricher.ApplyNamingPolicy(errors, JsonNamingPolicy.CamelCase);

        errors["name"].ShouldBe(["a", "b"], ignoreOrder: true);
    }
}
