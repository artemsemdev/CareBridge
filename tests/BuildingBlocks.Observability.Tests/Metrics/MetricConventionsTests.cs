using System.Diagnostics.Metrics;
using CareBridge.BuildingBlocks.Observability.Metrics;
using Microsoft.Extensions.DependencyInjection;

namespace BuildingBlocks.Observability.Tests.Metrics;

/// <summary>The metric naming, unit and tag rules, and their enforcement when meters, instruments and tags are created.</summary>
public sealed class MetricConventionsTests
{
    private enum Level
    {
        Low,
        High,
    }

    [Theory]
    [InlineData("CareBridge.Monitoring")]
    [InlineData("CareBridge.CareManagement")]
    [InlineData("CareBridge.Insights.Projections")]
    public void MeterName_Valid(string name) => MetricConventions.IsValidMeterName(name).ShouldBeTrue();

    [Theory]
    [InlineData("CareBridge")]
    [InlineData("carebridge.monitoring")]
    [InlineData("CareBridge.monitoring")]
    [InlineData("Monitoring")]
    [InlineData("CareBridge.Care-Management")]
    [InlineData("")]
    [InlineData(null)]
    public void MeterName_Invalid(string? name) => MetricConventions.IsValidMeterName(name).ShouldBeFalse();

    [Theory]
    [InlineData("carebridge.cases.opened")]
    [InlineData("carebridge.alerts.raised")]
    [InlineData("carebridge.tasks.sla_breached")]
    [InlineData("carebridge.messaging.dead_letters.count")]
    public void InstrumentName_Valid(string name) => MetricConventions.IsValidInstrumentName(name).ShouldBeTrue();

    [Theory]
    [InlineData("carebridge.cases")]
    [InlineData("CareBridge.cases.opened")]
    [InlineData("carebridge.Cases.opened")]
    [InlineData("cases.opened")]
    [InlineData("carebridge.cases-opened.total")]
    [InlineData("carebridge.cases.1opened")]
    [InlineData("carebridge..opened")]
    [InlineData(null)]
    public void InstrumentName_Invalid(string? name) => MetricConventions.IsValidInstrumentName(name).ShouldBeFalse();

    [Fact]
    public void InstrumentName_LongerThan255Characters_IsInvalid()
    {
        var name = "carebridge.things." + new string('a', MetricConventions.MaxInstrumentNameLength);

        MetricConventions.IsValidInstrumentName(name).ShouldBeFalse();
    }

    [Theory]
    [InlineData("{case}")]
    [InlineData("{dead_letter}")]
    [InlineData("s")]
    [InlineData("By")]
    [InlineData("1")]
    public void Unit_Valid(string unit) => MetricConventions.IsValidUnit(unit).ShouldBeTrue();

    [Theory]
    [InlineData("cases")]
    [InlineData("ms")]
    [InlineData("seconds")]
    [InlineData("{Case}")]
    [InlineData("")]
    [InlineData(null)]
    public void Unit_Invalid(string? unit) => MetricConventions.IsValidUnit(unit).ShouldBeFalse();

    [Theory]
    [InlineData("carebridge.alert.severity")]
    [InlineData("carebridge.observation.type")]
    [InlineData("error.type")]
    [InlineData("carebridge.task.priority")]
    public void TagKey_Valid(string key) => MetricConventions.IsValidTagKey(key).ShouldBeTrue();

    [Theory]
    [InlineData("carebridge.patient.name")]
    [InlineData("carebridge.patient_name")]
    [InlineData("carebridge.case.id")]
    [InlineData("carebridge.case_id")]
    [InlineData("carebridge.alert.title")]
    [InlineData("carebridge.alert.description")]
    [InlineData("carebridge.observation.value")]
    [InlineData("carebridge.contact.email")]
    [InlineData("carebridge.patient.dob")]
    [InlineData("carebridge.patient.mrn")]
    [InlineData("carebridge.notification.recipient")]
    [InlineData("Carebridge.Alert.Severity")]
    [InlineData("severity")]
    [InlineData(null)]
    public void TagKey_Invalid(string? key) => MetricConventions.IsValidTagKey(key).ShouldBeFalse();

    [Fact]
    public void CreateCareBridgeMeter_InvalidName_Throws()
    {
        using var services = new ServiceCollection().AddMetrics().BuildServiceProvider();
        var factory = services.GetRequiredService<IMeterFactory>();

        Should.Throw<ArgumentException>(() => factory.CreateCareBridgeMeter("Monitoring")).ParamName.ShouldBe("name");
    }

    [Fact]
    public void CreateCareBridgeCounter_ValidDefinition_CreatesTheCounter()
    {
        using var services = new ServiceCollection().AddMetrics().BuildServiceProvider();
        var meter = services.GetRequiredService<IMeterFactory>().CreateCareBridgeMeter("CareBridge.Tests");

        var counter = meter.CreateCareBridgeCounter("carebridge.widgets.made", "{widget}", "Widgets made.");

        counter.Name.ShouldBe("carebridge.widgets.made");
        counter.Unit.ShouldBe("{widget}");
        counter.Meter.Name.ShouldBe("CareBridge.Tests");
    }

    [Theory]
    [InlineData("widgets.made", "{widget}", "name")]
    [InlineData("carebridge.widgets.made", "widgets", "unit")]
    public void CreateCareBridgeCounter_InvalidDefinition_Throws(string name, string unit, string parameter)
    {
        using var services = new ServiceCollection().AddMetrics().BuildServiceProvider();
        var meter = services.GetRequiredService<IMeterFactory>().CreateCareBridgeMeter("CareBridge.Tests");

        Should.Throw<ArgumentException>(() => meter.CreateCareBridgeCounter(name, unit, "Widgets made.")).ParamName.ShouldBe(parameter);
    }

    [Fact]
    public void CreateCareBridgeCounter_OnANonCareBridgeMeter_Throws()
    {
        using var meter = new Meter("Contoso.Widgets");

        Should.Throw<ArgumentException>(() => meter.CreateCareBridgeCounter("carebridge.widgets.made", "{widget}", "Widgets made."));
    }

    [Fact]
    public void MetricTagKey_ForbiddenKey_Throws()
    {
        var exception = Should.Throw<ArgumentException>(() => MetricTagKey.Create("carebridge.patient.name"));

        exception.Message.ShouldContain("never a name, free text, a reading or an identifier");
    }

    [Fact]
    public void MetricTagKey_EnumValue_IsTheMemberName()
    {
        var key = MetricTagKey.Create("carebridge.test.level");

        key.With(Level.High).ShouldBe(new KeyValuePair<string, object?>("carebridge.test.level", "High"));
    }

    [Fact]
    public void MetricTagKey_UndefinedEnumValue_IsOther()
    {
        var key = MetricTagKey.Create("carebridge.test.level");

        key.With((Level)42).Value.ShouldBe(MetricTagKey.OtherValue);
    }

    [Fact]
    public void MetricTagKey_Flag_IsABoolean()
    {
        MetricTagKey.Create("carebridge.test.escalated").With(true).Value.ShouldBe(true);
    }
}
