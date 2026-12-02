using System.Net;
using System.Net.Http.Json;
using BuildingBlocks.Api.Tests.Infrastructure;

namespace BuildingBlocks.Api.Tests.Components;

/// <summary>Built-in Minimal API validation (DataAnnotations, async attributes) returns RFC 9457 validation problems.</summary>
public sealed class ValidationTests(SampleApiFactory factory) : IClassFixture<SampleApiFactory>
{
    private const string Widgets = "/api/v1/widgets";

    [Fact]
    public async Task CreateWidget_WithInvalidBody_Returns400ValidationProblemForEveryField()
    {
        using var client = factory.CreateClient();

        using var response = await client.PostAsJsonAsync(
            Widgets, new { name = " ", code = (string?)null, quantity = 0 }, TestContext.Current.CancellationToken);

        var problem = await Problem.ReadAsync(response, HttpStatusCode.BadRequest, Widgets);
        problem.Errors.Keys.ShouldBe(["name", "code", "quantity"], ignoreOrder: true);
        problem.Errors["quantity"].ShouldHaveSingleItem().ShouldContain("between 1 and 1000");
    }

    [Fact]
    public async Task CreateWidget_WithCodeInUse_Returns400FromAsyncValidation()
    {
        using var client = factory.CreateClient();
        var code = $"AV-{Guid.NewGuid():N}";
        using var first = await client.PostAsJsonAsync(
            Widgets, new { name = "Glucose meter", code, quantity = 3 }, TestContext.Current.CancellationToken);
        first.StatusCode.ShouldBe(HttpStatusCode.Created);

        using var response = await client.PostAsJsonAsync(
            Widgets, new { name = "Glucose meter", code = code.ToLowerInvariant(), quantity = 3 }, TestContext.Current.CancellationToken);

        var problem = await Problem.ReadAsync(response, HttpStatusCode.BadRequest, Widgets);
        problem.Errors["code"].ShouldBe(["The code is already in use."]);
    }

    [Fact]
    public async Task GetWidget_WithRouteValueOutOfRange_Returns400ValidationProblem()
    {
        using var client = factory.CreateClient();

        using var response = await client.GetAsync($"{Widgets}/0", TestContext.Current.CancellationToken);

        var problem = await Problem.ReadAsync(response, HttpStatusCode.BadRequest, $"{Widgets}/0");
        problem.Errors.ShouldContainKey("number");
    }

    [Fact]
    public async Task CreateWidget_WithMalformedJson_Returns400Problem()
    {
        using var client = factory.CreateClient();
        using var content = new StringContent("{ \"name\": ", System.Text.Encoding.UTF8, "application/json");

        using var response = await client.PostAsync(Widgets, content, TestContext.Current.CancellationToken);

        await Problem.ReadAsync(response, HttpStatusCode.BadRequest, Widgets);
    }
}
