using System.Diagnostics;
using System.Net;
using System.Text.Json;
using CareBridge.BuildingBlocks.Testing.Auth;
using CareBridge.BuildingBlocks.Testing.Categories;
using CareBridge.BuildingBlocks.Testing.Containers;
using CareBridge.DeviceSimulator.Identity;
using CareBridge.DeviceSimulator.Monitoring;
using CareBridge.DeviceSimulator.Scenarios;
using CareBridge.DeviceSimulator.Simulation;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Options;
using Npgsql;

namespace DeviceSimulator.Tests.Integration;

/// <summary>
/// The simulator against the real Monitoring API, with its client credentials identity: its readings land, a retry with
/// the same key stores them once, and a token without the <c>Observations.Ingest</c> role is refused with a 403.
/// </summary>
/// <param name="fixture">The API and the simulator's host.</param>
public sealed class SimulatorIngestionTests(MonitoringIngestionFixture fixture) : IClassFixture<MonitoringIngestionFixture>
{
    private static CancellationToken CancellationToken => TestContext.Current.CancellationToken;

    [IntegrationFact]
    public async Task Tick_RecordsTheDueReadingsOfEveryDemoPatientWithinTheFirstTick()
    {
        var options = fixture.Simulator.GetRequiredService<IOptions<DeviceSimulatorOptions>>().Value;
        var before = await CountByCaseAsync();

        // A run that started 30 s ago at the default 2880x: 24 h of scenario time, samples 0 to 12, are due at once.
        var stopwatch = Stopwatch.StartNew();
        var run = new SimulationRun(DemoPatients.All, options, DateTimeOffset.UtcNow.AddSeconds(-30));
        var worker = ActivatorUtilities.CreateInstance<SimulationWorker>(fixture.Simulator);
        await worker.TickAsync(run, CancellationToken);
        stopwatch.Stop();

        run.Pending.ShouldBe(0);
        run.InFlight.ShouldBe(0, "the batch was stored, not kept for a retry");
        stopwatch.Elapsed.ShouldBeLessThan(TimeSpan.FromMinutes(2), "readings land within two minutes of the start");
        var after = await CountByCaseAsync();
        foreach (var patient in DemoPatients.All)
        {
            var expected = ScenarioGenerator.Generate(patient, options.Seed, options.SampleInterval, 0, run.NextSample).Count();
            (after[patient.CaseId] - before.GetValueOrDefault(patient.CaseId)).ShouldBe(expected, patient.PatientRef);
        }

        fixture.Identity.TokenRequests.ShouldBeGreaterThanOrEqualTo(1);
    }

    [IntegrationFact]
    public async Task RecordBatch_ReadingsAreStoredAsDeviceReadingsAndReadableByTheCareTeam()
    {
        var caseId = Guid.CreateVersion7();
        var taken = DateTimeOffset.UtcNow.AddMinutes(-1);
        var batch = ReadingBatch.Create(
        [
            new DeviceReading(caseId, VitalSign.BodyWeight.Code, 86.9m, VitalSign.BodyWeight.Unit, taken),
            new DeviceReading(caseId, VitalSign.OxygenSaturation.Code, 91m, VitalSign.OxygenSaturation.Unit, taken),
        ]);

        var result = await Monitoring().RecordBatchAsync(batch, CancellationToken);

        result.Outcome.ShouldBe(BatchOutcome.Stored, result.Detail);
        using var cora = fixture.Api.CreateClient(Personas.Cora);
        using var response = await cora.GetAsync(new Uri($"/api/v1/cases/{caseId}/observations", UriKind.Relative), CancellationToken);
        var body = await response.Content.ReadAsStringAsync(CancellationToken);
        response.StatusCode.ShouldBe(HttpStatusCode.OK, body);
        var items = JsonElement.Parse(body).GetProperty("items").EnumerateArray().ToList();
        items.Select(item => item.GetProperty("code").GetString()).ShouldBe(["29463-7", "59408-5"], ignoreOrder: true);
        items.ShouldAllBe(item => item.GetProperty("source").GetString() == "device");
    }

    [IntegrationFact]
    public async Task RecordBatch_SentAgainWithTheSameKey_IsStoredOnce()
    {
        var caseId = Guid.CreateVersion7();
        var batch = ReadingBatch.Create([new DeviceReading(caseId, VitalSign.HeartRate.Code, 88m, VitalSign.HeartRate.Unit, DateTimeOffset.UtcNow.AddMinutes(-1))]);
        var monitoring = Monitoring();

        (await monitoring.RecordBatchAsync(batch, CancellationToken)).Outcome.ShouldBe(BatchOutcome.Stored);
        (await monitoring.RecordBatchAsync(batch, CancellationToken)).Outcome.ShouldBe(BatchOutcome.Stored);

        (await CountAsync(caseId)).ShouldBe(1L);
    }

    [IntegrationFact]
    public async Task RecordBatch_ClientWithoutTheRole_Gets403AndStoresNothing()
    {
        var tokens = fixture.Simulator.GetRequiredService<ClientCredentialsTokenClient>();
        var issueToken = fixture.Identity.IssueToken;
        fixture.Identity.IssueToken = () => fixture.Api.Tokens.CreateToken(MachineClients.DeviceSimulator, roles: []);
        tokens.Invalidate();
        try
        {
            var caseId = Guid.CreateVersion7();
            var batch = ReadingBatch.Create([new DeviceReading(caseId, VitalSign.HeartRate.Code, 88m, VitalSign.HeartRate.Unit, DateTimeOffset.UtcNow.AddMinutes(-1))]);

            var result = await Monitoring().RecordBatchAsync(batch, CancellationToken);

            result.Outcome.ShouldBe(BatchOutcome.Rejected);
            result.Status.ShouldBe(HttpStatusCode.Forbidden);
            (await CountAsync(caseId)).ShouldBe(0L);
        }
        finally
        {
            fixture.Identity.IssueToken = issueToken;
            tokens.Invalidate();
        }
    }

    private MonitoringClient Monitoring() => fixture.Simulator.CreateScope().ServiceProvider.GetRequiredService<MonitoringClient>();

    private async Task<long> CountAsync(Guid caseId)
    {
        await using var connection = await fixture.Api.Database.OpenConnectionAsync(CancellationToken);
        await using var command = new NpgsqlCommand("select count(*) from observations where case_id = @id", connection);
        command.Parameters.AddWithValue("id", caseId);
        return (long)(await command.ExecuteScalarAsync(CancellationToken))!;
    }

    private async Task<Dictionary<Guid, long>> CountByCaseAsync()
    {
        await using var connection = await fixture.Api.Database.OpenConnectionAsync(CancellationToken);
        await using var command = new NpgsqlCommand("select case_id, count(*) from observations group by case_id", connection);
        await using var reader = await command.ExecuteReaderAsync(CancellationToken);
        var counts = new Dictionary<Guid, long>();
        while (await reader.ReadAsync(CancellationToken))
        {
            counts[reader.GetGuid(0)] = reader.GetInt64(1);
        }

        return counts;
    }
}
