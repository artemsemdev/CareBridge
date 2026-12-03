using System.Diagnostics.Metrics;
using CareManagement.Api.Infrastructure.Telemetry;
using CareManagement.Domain.CarePlans;
using CareManagement.Domain.Common;
using Microsoft.Extensions.DependencyInjection;

namespace CareManagement.Api.Tests.Infrastructure;

/// <summary>
/// The care-plan metrics, recorded from the domain events of a committed change: one milestone transition per milestone
/// event, tagged with the status it moved to, and one completed plan per <see cref="CarePlanCompleted"/>.
/// </summary>
public sealed class CareManagementMetricsTests
{
    [Fact]
    public void CarePlanChanged_RecordsEachMilestoneTransitionByStatusAndThePlansCompletion()
    {
        using var services = new ServiceCollection().AddMetrics().BuildServiceProvider();
        var metrics = new CareManagementMetrics(services.GetRequiredService<IMeterFactory>());
        var recorded = new List<(string Instrument, long Value, string? Status)>();
        using var listener = new MeterListener();
        listener.InstrumentPublished = (instrument, meterListener) =>
        {
            if (instrument.Meter.Name == CareManagementTelemetry.Name)
            {
                meterListener.EnableMeasurementEvents(instrument);
            }
        };
        listener.SetMeasurementEventCallback<long>((instrument, value, tags, _) =>
        {
            string? status = null;
            foreach (var tag in tags)
            {
                if (tag.Key == "carebridge.milestone.status")
                {
                    status = (string?)tag.Value;
                }
            }

            recorded.Add((instrument.Name, value, status));
        });
        listener.Start();
        var (plan, caseId, milestone, now) = (Guid.NewGuid(), Guid.NewGuid(), Guid.NewGuid(), DateTimeOffset.UnixEpoch);
        var dueOn = new DateOnly(2026, 12, 1);

        metrics.CarePlanChanged(
        [
            new MilestoneBecameDue(plan, caseId, milestone, "follow-up-call-48h", dueOn, now),
            new MilestoneMissed(plan, caseId, milestone, "follow-up-call-48h", dueOn, now),
            new MilestoneCompleted(plan, caseId, Guid.NewGuid(), "medication-reconciliation", MilestoneStatus.Due, MilestoneSource.Manual, now),
            new MilestoneSkipped(plan, caseId, Guid.NewGuid(), "thirty-day-review", MilestoneStatus.Pending, now),
            new CarePlanCompleted(plan, caseId, now),
            new CarePlanActivated(plan, caseId, now),
        ]);

        recorded.ShouldBe(
        [
            (CareManagementMetrics.MilestonesTransitioned, 1L, "Due"),
            (CareManagementMetrics.MilestonesTransitioned, 1L, "Missed"),
            (CareManagementMetrics.MilestonesTransitioned, 1L, "Completed"),
            (CareManagementMetrics.MilestonesTransitioned, 1L, "Skipped"),
            (CareManagementMetrics.CarePlansCompleted, 1L, null),
        ]);
        IDomainEvent[] none = [];
        Should.NotThrow(() => metrics.CarePlanChanged(none));
    }
}
