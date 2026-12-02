using System.Net;
using System.Net.Http.Json;
using BuildingBlocks.Api.SampleApi.Widgets;
using BuildingBlocks.Api.Tests.Infrastructure;

namespace BuildingBlocks.Api.Tests.Components;

/// <summary>URL-segment versioning: <c>/api/v1</c> and <c>/api/v2</c> route side by side; anything else is a 404 problem.</summary>
public sealed class VersioningTests(SampleApiFactory factory) : IClassFixture<SampleApiFactory>
{
    [Fact]
    public async Task SameResource_IsServedPerVersion()
    {
        using var client = factory.CreateClient();
        var number = await ProblemDetailsTests.CreateWidgetAsync(client);

        var v1 = await client.GetFromJsonAsync<WidgetResponse>($"/api/v1/widgets/{number}", TestContext.Current.CancellationToken);
        var v2 = await client.GetFromJsonAsync<WidgetV2Response>($"/api/v2/widgets/{number}", TestContext.Current.CancellationToken);

        v1!.Name.ShouldBe("Pulse oximeter");
        v2!.DisplayName.ShouldStartWith("Pulse oximeter (PD-");
    }

    [Theory]
    [InlineData("/widgets/1")]
    [InlineData("/api/widgets/1")]
    [InlineData("/api/v3/widgets/1")]
    public async Task UnversionedOrUnknownVersion_Returns404Problem(string route)
    {
        using var client = factory.CreateClient();

        using var response = await client.GetAsync(route, TestContext.Current.CancellationToken);

        await Problem.ReadAsync(response, HttpStatusCode.NotFound, route);
    }
}
