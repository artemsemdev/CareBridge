using System.Net;
using System.Net.Http.Json;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.Testing;
using SampleContext.Api.Features.GetExampleItem;
using SampleContext.Api.Features.OpenExampleItem;

namespace SampleContext.Api.Tests.Features;

public sealed class ExampleItemEndpointsTests(WebApplicationFactory<Program> factory)
    : IClassFixture<WebApplicationFactory<Program>>
{
    private const string Route = "/api/v1/example-items";

    [Fact]
    public async Task OpenExampleItem_WithValidTitle_Returns201WithLocation()
    {
        using var client = factory.CreateClient();

        using var response = await client.PostAsJsonAsync(
            Route, new { title = "Follow-up call" }, TestContext.Current.CancellationToken);

        response.StatusCode.ShouldBe(HttpStatusCode.Created);
        var body = await response.Content.ReadFromJsonAsync<OpenExampleItemResponse>(TestContext.Current.CancellationToken);
        body.ShouldNotBeNull();
        body.Title.ShouldBe("Follow-up call");
        body.Status.ShouldBe("Open");
        response.Headers.Location.ShouldBe(new Uri($"{Route}/{body.Id}", UriKind.Relative));
    }

    [Fact]
    public async Task OpenExampleItem_WithBlankTitle_Returns400ValidationProblem()
    {
        using var client = factory.CreateClient();

        using var response = await client.PostAsJsonAsync(
            Route, new { title = " " }, TestContext.Current.CancellationToken);

        response.StatusCode.ShouldBe(HttpStatusCode.BadRequest);
        response.Content.Headers.ContentType?.MediaType.ShouldBe("application/problem+json");
        var problem = await response.Content.ReadFromJsonAsync<ValidationProblemDetails>(TestContext.Current.CancellationToken);
        problem.ShouldNotBeNull();
        problem.Errors.ShouldContainKey("title");
    }

    [Fact]
    public async Task GetExampleItem_AfterOpen_ReturnsItem()
    {
        using var client = factory.CreateClient();
        using var created = await client.PostAsJsonAsync(
            Route, new { title = "Medication review" }, TestContext.Current.CancellationToken);
        var opened = await created.Content.ReadFromJsonAsync<OpenExampleItemResponse>(TestContext.Current.CancellationToken);
        opened.ShouldNotBeNull();

        var item = await client.GetFromJsonAsync<GetExampleItemResponse>(
            $"{Route}/{opened.Id}", TestContext.Current.CancellationToken);

        item.ShouldNotBeNull();
        item.Id.ShouldBe(opened.Id);
        item.Title.ShouldBe("Medication review");
        item.ClosedAt.ShouldBeNull();
    }

    [Fact]
    public async Task GetExampleItem_WhenMissing_Returns404()
    {
        using var client = factory.CreateClient();

        using var response = await client.GetAsync($"{Route}/{Guid.NewGuid()}", TestContext.Current.CancellationToken);

        response.StatusCode.ShouldBe(HttpStatusCode.NotFound);
    }

    [Fact]
    public async Task GetExampleItem_WithEmptyId_Returns400ValidationProblem()
    {
        using var client = factory.CreateClient();

        using var response = await client.GetAsync($"{Route}/{Guid.Empty}", TestContext.Current.CancellationToken);

        response.StatusCode.ShouldBe(HttpStatusCode.BadRequest);
    }
}
