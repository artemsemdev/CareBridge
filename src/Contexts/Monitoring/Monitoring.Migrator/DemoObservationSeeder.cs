using CareBridge.BuildingBlocks.Data.Seeding;
using Microsoft.EntityFrameworkCore;
using Monitoring.Api.Infrastructure.Persistence;
using Monitoring.Domain.Common;
using Monitoring.Domain.Observations;

namespace Monitoring.Migrator;

/// <summary>
/// Seeds a week of synthetic home readings for the local demo (ADR-010: synthetic data only), for three of
/// care-management's demo patients: heart failure (<c>PT-900001</c>: weight, blood pressure, heart rate), COPD
/// (<c>PT-900002</c>: oxygen saturation, heart rate) and type 2 diabetes (<c>PT-900004</c>: blood glucose). The values are
/// plausible and computed, not random, so every run seeds the same series; the heart-failure weight rises by 2.2 kg within
/// 48 hours on each of the last two days, which the weight-gain rule (<c>trend.weight-gain</c>, #70) grades as high. Each reading is recorded through the
/// domain (<see cref="Observation.Record"/>), with the same checks as the API, two minutes after it was taken.
/// </summary>
/// <remarks>
/// <para>
/// The readings use the demo caseload's fixed case ids (<see cref="CaseIdOf"/>), which care-management's demo seeder gives
/// its cases and the device simulator (tools/DeviceSimulator) sends readings for: <c>PT-900001</c> is
/// <c>0190d000-0000-7000-8000-000000900001</c>. They are literals here because no context references another's projects;
/// docs/developer/demo-data.md is the one list of them.
/// </para>
/// <para>
/// Idempotent: it does nothing when the table already has an observation, because the migrator runs on every start.
/// Seeders run in the migrator only, after the migrations, and publish no integration events: seed data is not a
/// business fact.
/// </para>
/// </remarks>
internal sealed class DemoObservationSeeder(TimeProvider timeProvider) : ISeeder<MonitoringDbContext>
{
    /// <summary>The days of readings, counting back from today.</summary>
    public const int Days = 7;

    /// <summary>The synthetic patient references whose cases get readings, as in care-management's demo caseload.</summary>
    public static IReadOnlyList<string> PatientRefs { get; } = ["PT-900001", "PT-900002", "PT-900004"];

    /// <summary>
    /// The fixed demo case id of a synthetic patient (docs/developer/demo-data.md): <c>PT-900001</c> is
    /// <c>0190d000-0000-7000-8000-000000900001</c>, the id care-management's demo seeder gives the case.
    /// </summary>
    /// <param name="patientRef">The synthetic patient reference.</param>
    /// <returns>The case id.</returns>
    public static Guid CaseIdOf(string patientRef)
    {
        ArgumentNullException.ThrowIfNull(patientRef);
        return Guid.Parse($"0190d000-0000-7000-8000-{patientRef["PT-".Length..].PadLeft(12, '0')}");
    }

    /// <summary>Gets the number of readings the seeder records.</summary>
    public static int Count => Readings(DateOnly.FromDateTime(DateTime.UnixEpoch)).Count();

    /// <inheritdoc />
    public async Task SeedAsync(MonitoringDbContext context, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(context);

        if (await context.Observations.AnyAsync(cancellationToken))
        {
            return;
        }

        // Yesterday is the last full day, so no reading is ever in the future of the migrator's clock.
        var yesterday = DateOnly.FromDateTime(timeProvider.GetUtcNow().UtcDateTime).AddDays(-1);
        foreach (var (caseId, type, value, effectiveAt, source) in Readings(yesterday))
        {
            var recordedAt = effectiveAt.AddMinutes(2);
            context.Observations.Add(Expect(Observation.Record(
                caseId,
                Expect(Measurement.Create(type, value, type.Unit)),
                Expect(EffectiveTime.Create(effectiveAt, recordedAt)),
                source,
                recordedAt)));
        }

        await context.SaveChangesAsync(cancellationToken);
    }

    /// <summary>The readings, for the <see cref="Days"/> days that end on <paramref name="lastDay"/>.</summary>
    private static IEnumerable<DemoReading> Readings(DateOnly lastDay)
    {
        var heartFailure = CaseIdOf(PatientRefs[0]);
        var copd = CaseIdOf(PatientRefs[1]);
        var diabetes = CaseIdOf(PatientRefs[2]);

        for (var day = 0; day < Days; day++)
        {
            var date = lastDay.AddDays(day - (Days - 1));

            // Heart failure: a morning weight from the home scale, flat and then up by 1.1 kg a day over the last three
            // days, 2.2 kg within 48 hours (trend.weight-gain); blood pressure and heart rate morning and evening from the cuff.
            var gain = Math.Max(0, day - (Days - 4)) * 1.1m;
            yield return new(heartFailure, ObservationType.BodyWeight, 82.4m + (day % 2 * 0.2m) + gain, At(date, 7, 5), ObservationSource.Device);
            foreach (var (hour, offset) in new[] { (7, 0), (19, 6) })
            {
                yield return new(heartFailure, ObservationType.SystolicBloodPressure, 128 + offset + (day % 3 * 2), At(date, hour, 10), ObservationSource.Device);
                yield return new(heartFailure, ObservationType.DiastolicBloodPressure, 80 + (offset / 2) + (day % 2), At(date, hour, 10), ObservationSource.Device);
                yield return new(heartFailure, ObservationType.HeartRate, 74 + offset + (day % 4), At(date, hour, 10), ObservationSource.Device);
            }

            // COPD: oxygen saturation and heart rate from the pulse oximeter, morning and evening.
            foreach (var (hour, offset) in new[] { (8, 0), (20, 1) })
            {
                yield return new(copd, ObservationType.OxygenSaturation, 93 - offset - (day % 3 == 2 ? 1 : 0), At(date, hour, 30), ObservationSource.Device);
                yield return new(copd, ObservationType.HeartRate, 86 + (offset * 3) + (day % 3), At(date, hour, 30), ObservationSource.Device);
            }

            // Type 2 diabetes: finger-stick glucose before meals, typed in by the coordinator during the daily call.
            foreach (var (hour, baseline) in new[] { (7, 142m), (12, 168m), (18, 155m) })
            {
                yield return new(diabetes, ObservationType.BloodGlucose, baseline + (day % 4 * 6) - (day * 2), At(date, hour, 45), ObservationSource.Manual);
            }
        }
    }

    private static DateTimeOffset At(DateOnly date, int hour, int minute) => new(date.ToDateTime(new TimeOnly(hour, minute)), TimeSpan.Zero);

    // The seed data is computed from constants and valid, so a refusal is a programming error that fails the migrator
    // (exit code 1).
    private static T Expect<T>(Result<T> result)
        where T : notnull => result switch
        {
            T value => value,
            DomainError error => throw new InvalidOperationException($"The demo seed data is invalid: {error}."),
        };

    /// <summary>One seeded reading.</summary>
    private sealed record DemoReading(Guid CaseId, ObservationType Type, decimal Value, DateTimeOffset EffectiveAt, ObservationSource Source);
}
