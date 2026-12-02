using System.Diagnostics;
using System.Diagnostics.Metrics;
using System.Net;
using System.Net.Http.Json;
using CareBridge.BuildingBlocks.Data.Conventions;
using CareBridge.BuildingBlocks.Testing.Auth;
using CareBridge.BuildingBlocks.Testing.Categories;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using SampleContext.Api.Features.GetExampleItem;
using SampleContext.Api.Features.OpenExampleItem;
using SampleContext.Api.Infrastructure.Persistence;
using SampleContext.Api.Infrastructure.Telemetry;
using SampleContext.Api.Tests.Infrastructure;

namespace SampleContext.Api.Tests.Features;

[Collection(SampleContextApiTestGroup.Name)]
public sealed class ExampleItemEndpointsTests(SampleContextApiFactory factory)
{
    private const string Route = "/api/v1/example-items";

    private static CancellationToken CancellationToken => TestContext.Current.CancellationToken;

    [IntegrationFact]
    public async Task OpenExampleItem_WithValidTitle_Returns201WithLocation()
    {
        using var client = factory.CreateClient(Personas.Cora);

        using var response = await client.PostAsJsonAsync(Route, new { title = "Follow-up call" }, CancellationToken);

        response.StatusCode.ShouldBe(HttpStatusCode.Created);
        var body = await response.Content.ReadFromJsonAsync<OpenExampleItemResponse>(CancellationToken);
        body.ShouldNotBeNull();
        body.Title.ShouldBe("Follow-up call");
        body.Status.ShouldBe("Open");
        response.Headers.Location.ShouldBe(new Uri($"{Route}/{body.Id}", UriKind.Relative));
    }

    [IntegrationFact]
    public async Task OpenExampleItem_RecordsTheTokensSubjectAsTheActor()
    {
        using var client = factory.CreateClient(Personas.Cora);

        using var response = await client.PostAsJsonAsync(Route, new { title = "Actor check" }, CancellationToken);

        var body = await response.Content.ReadFromJsonAsync<OpenExampleItemResponse>(CancellationToken);
        body.ShouldNotBeNull();
        await using var scope = factory.Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<SampleContextDbContext>();
        var createdBy = await db.ExampleItems
            .Where(item => item.Id == body.Id)
            .Select(item => EF.Property<string?>(item, AuditColumns.CreatedBy))
            .SingleAsync(CancellationToken);
        createdBy.ShouldBe(Personas.Cora.Subject); // from the validated token's sub, never from the request
    }

    [IntegrationFact]
    public async Task OpenExampleItem_WithBlankTitle_Returns400ValidationProblem()
    {
        using var client = factory.CreateClient(Personas.Cora);

        using var response = await client.PostAsJsonAsync(Route, new { title = " " }, CancellationToken);

        response.StatusCode.ShouldBe(HttpStatusCode.BadRequest);
        response.Content.Headers.ContentType?.MediaType.ShouldBe("application/problem+json");
        var problem = await response.Content.ReadFromJsonAsync<ValidationProblemDetails>(CancellationToken);
        problem.ShouldNotBeNull();
        problem.Errors.ShouldContainKey("title");
    }

    [IntegrationFact]
    public async Task OpenExampleItem_RecordsItsSpanAndMetric()
    {
        var spans = new List<Activity>();
        using var tracing = new ActivityListener
        {
            ShouldListenTo = source => source.Name == SampleContextTelemetry.Name,
            Sample = (ref ActivityCreationOptions<ActivityContext> _) => ActivitySamplingResult.AllDataAndRecorded,
            ActivityStopped = activity =>
            {
                lock (spans)
                {
                    spans.Add(activity);
                }
            },
        };
        ActivitySource.AddActivityListener(tracing);
        long opened = 0;
        using var metrics = new MeterListener
        {
            InstrumentPublished = (instrument, listener) =>
            {
                if (instrument.Meter.Name == SampleContextTelemetry.Name && instrument.Name == SampleContextMetrics.ExampleItemsOpened)
                {
                    listener.EnableMeasurementEvents(instrument);
                }
            },
        };
        metrics.SetMeasurementEventCallback<long>((_, value, _, _) => Interlocked.Add(ref opened, value));
        metrics.Start();
        using var client = factory.CreateClient(Personas.Cora);

        using var response = await client.PostAsJsonAsync(Route, new { title = "Discharge summary" }, CancellationToken);

        var body = await response.Content.ReadFromJsonAsync<OpenExampleItemResponse>(CancellationToken);
        body.ShouldNotBeNull();
        lock (spans)
        {
            spans.ShouldContain(span => span.DisplayName == "OpenExampleItem"
                && Equals(span.GetTagItem(SampleContextTelemetry.ExampleItemIdAttribute), body.Id));
        }

        Interlocked.Read(ref opened).ShouldBeGreaterThanOrEqualTo(1);
    }

    [IntegrationFact]
    public async Task GetExampleItem_AfterOpen_ReturnsItem()
    {
        using var client = factory.CreateClient(Personas.Cora);
        using var created = await client.PostAsJsonAsync(Route, new { title = "Medication review" }, CancellationToken);
        var opened = await created.Content.ReadFromJsonAsync<OpenExampleItemResponse>(CancellationToken);
        opened.ShouldNotBeNull();

        var item = await client.GetFromJsonAsync<GetExampleItemResponse>($"{Route}/{opened.Id}", CancellationToken);

        item.ShouldNotBeNull();
        item.Id.ShouldBe(opened.Id);
        item.Title.ShouldBe("Medication review");
        item.Status.ShouldBe("Open");
        item.OpenedAt.ShouldBe(opened.OpenedAt, TimeSpan.FromMilliseconds(1)); // PostgreSQL stores microseconds
        item.ClosedAt.ShouldBeNull();
    }

    [IntegrationFact]
    public async Task GetExampleItem_WhenMissing_Returns404()
    {
        using var client = factory.CreateClient(Personas.Cora);

        using var response = await client.GetAsync($"{Route}/{Guid.NewGuid()}", CancellationToken);

        response.StatusCode.ShouldBe(HttpStatusCode.NotFound);
    }

    [IntegrationFact]
    public async Task GetExampleItem_WithEmptyId_Returns400ValidationProblem()
    {
        using var client = factory.CreateClient(Personas.Cora);

        using var response = await client.GetAsync($"{Route}/{Guid.Empty}", CancellationToken);

        response.StatusCode.ShouldBe(HttpStatusCode.BadRequest);
    }
}
