using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Polly.CircuitBreaker;
using Polly.Timeout;

namespace CareBridge.DeviceSimulator.Monitoring;

/// <summary>
/// Sends readings to the monitoring context's batch API, <c>POST /api/v1/observations:batch</c>
/// (src/Contexts/Monitoring/README.md, "Batch ingest"): all or nothing, up to 500 readings, with the batch's
/// <c>Idempotency-Key</c>. The typed client's pipeline is ServiceDefaults' standard resilience handler (retries with
/// backoff, circuit breaker, timeouts) around the <see cref="Identity.ClientCredentialsHandler"/>, so a retry repeats the
/// same request with the same key and a fresh token, and the API replays instead of storing twice.
/// </summary>
/// <param name="httpClient">The client, with the monitoring API as its base address.</param>
internal sealed class MonitoringClient(HttpClient httpClient)
{
    /// <summary>The path of the batch endpoint.</summary>
    public const string BatchPath = "/api/v1/observations:batch";

    /// <summary>The header that makes the request idempotent.</summary>
    public const string IdempotencyKeyHeader = "Idempotency-Key";

    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);

    /// <summary>Sends one batch.</summary>
    /// <param name="batch">The batch and its key.</param>
    /// <param name="cancellationToken">A cancellation token.</param>
    /// <returns>Whether the readings were stored, should be sent again with the same key, or were refused for good.</returns>
    public async Task<BatchResult> RecordBatchAsync(ReadingBatch batch, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(batch);

        using var request = new HttpRequestMessage(HttpMethod.Post, new Uri(BatchPath, UriKind.Relative))
        {
            Content = JsonContent.Create(new BatchRequest([.. batch.Readings.Select(BatchItem.From)]), options: Json),
        };
        request.Headers.Add(IdempotencyKeyHeader, batch.IdempotencyKey.ToString("N"));

        try
        {
            using var response = await httpClient.SendAsync(request, cancellationToken);
            if (response.IsSuccessStatusCode)
            {
                return new BatchResult(BatchOutcome.Stored, response.StatusCode, Detail: null);
            }

            // The problem's title and the field names of a validation problem; never a reading.
            var detail = await response.Content.ReadAsStringAsync(cancellationToken);
            return new BatchResult(IsTransient(response.StatusCode) ? BatchOutcome.Retry : BatchOutcome.Rejected, response.StatusCode, detail);
        }
        catch (Exception exception) when (exception is HttpRequestException or TimeoutRejectedException or BrokenCircuitException
            || (exception is TaskCanceledException && !cancellationToken.IsCancellationRequested))
        {
            // Monitoring or the identity provider is down, or slower than the resilience timeouts: try again later, with
            // the same key, so a batch that was stored after all is replayed rather than stored twice.
            return new BatchResult(BatchOutcome.Retry, Status: null, exception.Message);
        }
    }

    // 401: the token was refused (and dropped by the handler); 409: the same key is still being processed; 408, 429 and
    // 5xx: the API or the platform is overloaded or failing. Everything else (400, 403, 413, 422) will not change by itself.
    private static bool IsTransient(HttpStatusCode status) =>
        status is HttpStatusCode.Unauthorized or HttpStatusCode.Conflict or HttpStatusCode.RequestTimeout or HttpStatusCode.TooManyRequests
        || (int)status >= 500;

    private sealed record BatchRequest(IReadOnlyList<BatchItem> Items);

    private sealed record BatchItem(
        Guid CaseId,
        string Code,
        decimal Value,
        string Unit,
        DateTimeOffset EffectiveAt,
        string Source)
    {
        // Every reading of the simulator comes from a (simulated) device feed.
        public static BatchItem From(DeviceReading reading) =>
            new(reading.CaseId, reading.Code, reading.Value, reading.Unit, reading.EffectiveAt, "device");
    }
}

/// <summary>A reading as the batch API takes it.</summary>
/// <param name="CaseId">The demo case.</param>
/// <param name="Code">The LOINC code.</param>
/// <param name="Value">The value, with the device's decimals.</param>
/// <param name="Unit">The UCUM unit.</param>
/// <param name="EffectiveAt">When the reading was taken.</param>
internal sealed record DeviceReading(Guid CaseId, string Code, decimal Value, string Unit, DateTimeOffset EffectiveAt);

/// <summary>Up to 500 readings sent in one request, with the key that makes the request idempotent.</summary>
/// <param name="IdempotencyKey">A fresh key per batch, kept for every retry of that batch.</param>
/// <param name="Readings">The readings.</param>
internal sealed record ReadingBatch(Guid IdempotencyKey, IReadOnlyList<DeviceReading> Readings)
{
    /// <summary>Creates a batch with a fresh key.</summary>
    /// <param name="readings">The readings.</param>
    /// <returns>The batch.</returns>
    public static ReadingBatch Create(IReadOnlyList<DeviceReading> readings) => new(Guid.NewGuid(), readings);
}

/// <summary>What became of a batch.</summary>
internal enum BatchOutcome
{
    /// <summary>Stored (or replayed: the same key was stored before).</summary>
    Stored,

    /// <summary>Not stored for a reason that may pass: send the same batch again, with the same key.</summary>
    Retry,

    /// <summary>Refused for good (a validation problem, a missing permission): sending it again would not help.</summary>
    Rejected,
}

/// <summary>The result of sending a batch.</summary>
/// <param name="Outcome">What became of it.</param>
/// <param name="Status">The status code, when the API answered.</param>
/// <param name="Detail">The problem or error, for the log.</param>
internal sealed record BatchResult(BatchOutcome Outcome, HttpStatusCode? Status, string? Detail);
