using System.Net;
using System.Text.Json;
using CareBridge.DeviceSimulator.Monitoring;
using CareBridge.DeviceSimulator.Simulation;
using DeviceSimulator.Tests.Infrastructure;

namespace DeviceSimulator.Tests.Monitoring;

/// <summary>
/// The call to <c>POST /api/v1/observations:batch</c>: the body, the Idempotency-Key, and which answers are retried with
/// the same key and which drop the batch.
/// </summary>
public sealed class MonitoringClientTests
{
    private static readonly Guid CaseId = Guid.Parse("0190d000-0000-7000-8000-000000900001");

    private static CancellationToken CancellationToken => TestContext.Current.CancellationToken;

    [Fact]
    public async Task RecordBatch_PostsTheReadingsAsDeviceReadingsWithTheBatchKey()
    {
        var api = new StubHandler(_ => new HttpResponseMessage(HttpStatusCode.OK));
        var batch = Batch();

        var result = await Client(api).RecordBatchAsync(batch, CancellationToken);

        result.Outcome.ShouldBe(BatchOutcome.Stored);
        var (request, body) = api.Requests.ShouldHaveSingleItem();
        request.Method.ShouldBe(HttpMethod.Post);
        request.RequestUri!.AbsolutePath.ShouldBe("/api/v1/observations:batch");
        request.Headers.GetValues("Idempotency-Key").ShouldBe([batch.IdempotencyKey.ToString("N")]);

        var items = JsonElement.Parse(body!).GetProperty("items").EnumerateArray().ToList();
        items.Count.ShouldBe(2);
        items[0].GetProperty("caseId").GetGuid().ShouldBe(CaseId);
        items[0].GetProperty("code").GetString().ShouldBe("29463-7");
        items[0].GetProperty("value").GetDecimal().ShouldBe(84.8m);
        items[0].GetProperty("unit").GetString().ShouldBe("kg");
        items[0].GetProperty("effectiveAt").GetDateTimeOffset().ShouldBe(batch.Readings[0].EffectiveAt);
        items.ShouldAllBe(item => item.GetProperty("source").GetString() == "device");
    }

    [Theory]
    [InlineData(HttpStatusCode.Unauthorized)]
    [InlineData(HttpStatusCode.RequestTimeout)]
    [InlineData(HttpStatusCode.Conflict)]
    [InlineData(HttpStatusCode.TooManyRequests)]
    [InlineData(HttpStatusCode.InternalServerError)]
    [InlineData(HttpStatusCode.BadGateway)]
    [InlineData(HttpStatusCode.ServiceUnavailable)]
    public async Task RecordBatch_PassingFailure_IsRetried(HttpStatusCode status)
    {
        var api = new StubHandler(_ => new HttpResponseMessage(status));

        var result = await Client(api).RecordBatchAsync(Batch(), CancellationToken);

        result.Outcome.ShouldBe(BatchOutcome.Retry);
        result.Status.ShouldBe(status);
    }

    [Theory]
    [InlineData(HttpStatusCode.BadRequest)]
    [InlineData(HttpStatusCode.Forbidden)]
    [InlineData(HttpStatusCode.RequestEntityTooLarge)]
    [InlineData(HttpStatusCode.UnprocessableEntity)]
    public async Task RecordBatch_LastingFailure_IsRejected(HttpStatusCode status)
    {
        var api = new StubHandler(_ => new HttpResponseMessage(status) { Content = new StringContent("{\"title\":\"refused\"}") });

        var result = await Client(api).RecordBatchAsync(Batch(), CancellationToken);

        result.Outcome.ShouldBe(BatchOutcome.Rejected);
        result.Status.ShouldBe(status);
        result.Detail.ShouldBe("{\"title\":\"refused\"}");
    }

    [Fact]
    public async Task RecordBatch_Unreachable_IsRetried()
    {
        var api = new StubHandler(_ => throw new HttpRequestException("Connection refused"));

        var result = await Client(api).RecordBatchAsync(Batch(), CancellationToken);

        result.Outcome.ShouldBe(BatchOutcome.Retry);
        result.Status.ShouldBeNull();
    }

    [Fact]
    public async Task RecordBatch_Cancelled_Throws()
    {
        using var cancellation = new CancellationTokenSource();
        await cancellation.CancelAsync();
        var api = new StubHandler(_ => new HttpResponseMessage(HttpStatusCode.OK));

        await Should.ThrowAsync<OperationCanceledException>(() => Client(api).RecordBatchAsync(Batch(), cancellation.Token));
    }

    [Theory]
    [InlineData(nameof(DeviceSimulatorOptions.MonitoringBaseAddress), "MonitoringBaseAddress")]
    [InlineData(nameof(DeviceSimulatorOptions.SampleInterval), "SampleInterval")]
    [InlineData(nameof(DeviceSimulatorOptions.SpeedFactor), "SpeedFactor")]
    [InlineData(nameof(DeviceSimulatorOptions.BatchInterval), "BatchInterval")]
    [InlineData(nameof(DeviceSimulatorOptions.MaxBatchSize), "MaxBatchSize")]
    [InlineData(nameof(DeviceSimulatorOptions.MaxPendingReadings), "MaxPendingReadings")]
    public void OptionsValidator_RefusesUnusableSettings(string setting, string expected)
    {
        var options = new DeviceSimulatorOptions();
        switch (setting)
        {
            case nameof(DeviceSimulatorOptions.MonitoringBaseAddress):
                options.MonitoringBaseAddress = new Uri("/relative", UriKind.Relative);
                break;
            case nameof(DeviceSimulatorOptions.SampleInterval):
                options.SampleInterval = TimeSpan.Zero;
                break;
            case nameof(DeviceSimulatorOptions.SpeedFactor):
                options.SpeedFactor = 0.5;
                break;
            case nameof(DeviceSimulatorOptions.BatchInterval):
                options.BatchInterval = TimeSpan.FromMilliseconds(10);
                break;
            case nameof(DeviceSimulatorOptions.MaxBatchSize):
                options.MaxBatchSize = DeviceSimulatorOptions.BatchLimit + 1;
                break;
            default:
                options.MaxPendingReadings = options.MaxBatchSize - 1;
                break;
        }

        var result = new DeviceSimulatorOptionsValidator().Validate(null, options);

        result.Failed.ShouldBeTrue();
        result.FailureMessage.ShouldContain(expected);
    }

    [Fact]
    public void OptionsValidator_AcceptsTheDefaults()
    {
        var options = new DeviceSimulatorOptions();

        new DeviceSimulatorOptionsValidator().Validate(null, options).Succeeded.ShouldBeTrue();
        options.MaxBatchSize.ShouldBe(500, "the batch API's limit");
        options.MonitoringBaseAddress.ShouldBe(new Uri("https+http://monitoring"), "Aspire service discovery, not the BFF");
    }

    private static MonitoringClient Client(StubHandler api) =>
        new(new HttpClient(api) { BaseAddress = new Uri("http://monitoring.test") });

    private static ReadingBatch Batch()
    {
        var taken = new DateTimeOffset(2026, 12, 1, 9, 0, 0, TimeSpan.Zero);
        return ReadingBatch.Create(
        [
            new DeviceReading(CaseId, "29463-7", 84.8m, "kg", taken),
            new DeviceReading(CaseId, "8867-4", 76m, "/min", taken),
        ]);
    }
}
