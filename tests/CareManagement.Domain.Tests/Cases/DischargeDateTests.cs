using CareManagement.Domain.Cases;
using CareManagement.Domain.Common;
using CareManagement.Domain.Tests.Support;
using static CareManagement.Domain.Tests.Support.Synthetic;

namespace CareManagement.Domain.Tests.Cases;

public sealed class DischargeDateTests
{
    private static readonly DateOnly Today = DateOnly.FromDateTime(Now.UtcDateTime);

    [Theory]
    [InlineData(0)]
    [InlineData(1)]
    [InlineData(30)]
    [InlineData(DischargeDate.MaxAgeInDays)]
    public void Create_TodayOrUpToAYearAgo_ReturnsDate(int daysAgo)
    {
        var date = Today.AddDays(-daysAgo);

        DischargeDate.Create(date, Now).ShouldSucceed().Value.ShouldBe(date);
    }

    [Theory]
    [InlineData(-1)]
    [InlineData(-30)]
    [InlineData(DischargeDate.MaxAgeInDays + 1)]
    [InlineData(3650)]
    public void Create_InTheFutureOrTooOld_ReturnsValidationFailed(int daysAgo)
    {
        var error = DischargeDate.Create(Today.AddDays(-daysAgo), Now).ShouldFailWith<DomainError.ValidationFailed>();

        error.Field.ShouldBe("dischargeDate");
    }

    [Fact]
    public void Create_UsesTheCalendarDateOfNowInItsOwnOffset()
    {
        // 2026-01-15 23:30 at UTC-05:00 is already 2026-01-16 in UTC; the local date decides.
        var lateEvening = new DateTimeOffset(2026, 1, 15, 23, 30, 0, TimeSpan.FromHours(-5));

        DischargeDate.Create(new DateOnly(2026, 1, 16), lateEvening).ShouldFailWith<DomainError.ValidationFailed>();
        DischargeDate.Create(new DateOnly(2026, 1, 15), lateEvening).ShouldSucceed();
    }

    [Fact]
    public void AddDays_ReturnsTheDateAfterDischarge()
    {
        Discharge.AddDays(7).ShouldBe(DischargedOn.AddDays(7));
        Discharge.ToString().ShouldBe("2026-01-14");
    }
}
