using System.Text.Json;
using CareBridge.BuildingBlocks.Contracts;
using ContractFixture.Current;

namespace Contracts.Tests.Envelope;

/// <summary>Tests the CloudEvents envelope, the contract identity and the JSON wire format in CareBridge.BuildingBlocks.Contracts.</summary>
public sealed class IntegrationEventEnvelopeTests
{
    // Synthetic values only. The traceparent is the example from the W3C Trace Context specification.
    private const string TraceParent = "00-4bf92f3577b34da6a3ce929d0e0e4736-00f067aa0ba902b7-01";

    private static readonly Guid EventId = Guid.Parse("0193a5c4-7a00-7000-8000-000000000001");
    private static readonly Guid CaseId = Guid.Parse("11111111-2222-4333-8444-555555555555");
    private static readonly DateTimeOffset OccurredAt = new(2026, 1, 15, 9, 30, 0, TimeSpan.FromHours(-5));
    private static readonly DateTimeOffset ReviewedAt = new(2026, 1, 15, 14, 30, 0, TimeSpan.Zero);

    private static readonly JsonSerializerOptions IndentedOptions = new(IntegrationEventJson.Options) { WriteIndented = true };

    private static CaseReviewed AReview() => new(
        CaseId: CaseId,
        Outcome: ReviewOutcome.FollowUp,
        ReviewReasonCode: "missed-milestone",
        FlagCodes: ["fall-risk"],
        Findings: [new ReviewFinding(Guid.Parse("22222222-3333-4444-8555-666666666666"), "bp-trend-up", ReviewedAt)],
        Score: 3,
        RiskIndex: 0.42m,
        EscalationNeeded: false,
        ReviewedAt: ReviewedAt);

    [Fact]
    public void Create_FillsTypeVersionAndSourceFromAttribute()
    {
        var envelope = IntegrationEventEnvelope.Create(AReview(), OccurredAt);

        envelope.ShouldSatisfyAllConditions(
            () => envelope.SpecVersion.ShouldBe("1.0"),
            () => envelope.Type.ShouldBe("carebridge.fixture.case-reviewed"),
            () => envelope.DataVersion.ShouldBe(1),
            () => envelope.Source.ShouldBe("/carebridge/fixture"),
            () => envelope.DataContentType.ShouldBe("application/json"));
    }

    [Fact]
    public void Create_WithoutId_UsesTimeOrderedGuid()
    {
        var envelope = IntegrationEventEnvelope.Create(AReview(), OccurredAt);

        envelope.Id.Version.ShouldBe(7);
    }

    [Fact]
    public void Create_StoresTimeInUtc()
    {
        var envelope = IntegrationEventEnvelope.Create(AReview(), OccurredAt);

        envelope.Time.ShouldSatisfyAllConditions(
            time => time.Offset.ShouldBe(TimeSpan.Zero),
            time => time.ShouldBe(OccurredAt));
    }

    [Theory]
    [InlineData("")]
    [InlineData("01-4bf92f3577b34da6a3ce929d0e0e4736-00f067aa0ba902b7-01")]
    [InlineData("00-4BF92F3577B34DA6A3CE929D0E0E4736-00f067aa0ba902b7-01")]
    [InlineData("00-00000000000000000000000000000000-00f067aa0ba902b7-01")]
    [InlineData("00-4bf92f3577b34da6a3ce929d0e0e4736-0000000000000000-01")]
    [InlineData("00-4bf92f3577b34da6a3ce929d0e0e4736-00f067aa0ba902b7")]
    public void Create_MalformedTraceParent_Throws(string traceParent)
    {
        var create = () => IntegrationEventEnvelope.Create(AReview(), OccurredAt, traceParent: traceParent);

        create.ShouldThrow<ArgumentException>().ParamName.ShouldBe("traceParent");
    }

    [Fact]
    public void Create_EventWithoutAttribute_Throws()
    {
        var create = () => IntegrationEventEnvelope.Create(new UnlabelledEvent(CaseId), OccurredAt);

        create.ShouldThrow<InvalidOperationException>().Message.ShouldContain("has no [IntegrationEvent(");
    }

    [Fact]
    public Task Serialize_WritesStructuredModeCloudEvent()
    {
        var envelope = IntegrationEventEnvelope.Create(
            AReview(), OccurredAt, subject: CaseId.ToString(), traceParent: TraceParent, id: EventId);

        var json = JsonSerializer.Serialize(envelope, IndentedOptions);

        return Verify(json, extension: "json").UseDirectory("../Snapshots");
    }

    [Fact]
    public void Deserialize_SerializedEnvelope_RoundTrips()
    {
        var json = JsonSerializer.Serialize(
            IntegrationEventEnvelope.Create(AReview(), OccurredAt, subject: CaseId.ToString(), traceParent: TraceParent, id: EventId),
            IntegrationEventJson.Options);

        var envelope = JsonSerializer.Deserialize<IntegrationEventEnvelope<CaseReviewed>>(json, IntegrationEventJson.Options);

        JsonSerializer.Serialize(envelope, IntegrationEventJson.Options).ShouldBe(json);
    }

    [Theory]
    [InlineData("""{"outcome":"FollowUp","reviewReasonCode":"x","flagCodes":[],"findings":[],"score":1,"riskIndex":null,"escalationNeeded":false,"reviewedAt":"2026-01-15T14:30:00+00:00"}""")]
    [InlineData("""{"caseId":"11111111-2222-4333-8444-555555555555","outcome":1,"reviewReasonCode":"x","flagCodes":[],"findings":[],"score":1,"riskIndex":null,"escalationNeeded":false,"reviewedAt":"2026-01-15T14:30:00+00:00"}""")]
    [InlineData("""{"caseId":"11111111-2222-4333-8444-555555555555","outcome":"FollowUp","reviewReasonCode":null,"flagCodes":[],"findings":[],"score":1,"riskIndex":null,"escalationNeeded":false,"reviewedAt":"2026-01-15T14:30:00+00:00"}""")]
    [InlineData("""{"caseId":"11111111-2222-4333-8444-555555555555","outcome":"FollowUp","reviewReasonCode":"x","flagCodes":[],"findings":[],"score":"1","riskIndex":null,"escalationNeeded":false,"reviewedAt":"2026-01-15T14:30:00+00:00"}""")]
    public void Deserialize_PayloadBreakingTheContract_Throws(string payload)
    {
        var deserialize = () => JsonSerializer.Deserialize<CaseReviewed>(payload, IntegrationEventJson.Options);

        deserialize.ShouldThrow<JsonException>();
    }

    [Fact]
    public void Descriptor_DerivesNamesFromAttributeOnly()
    {
        var descriptor = IntegrationEventDescriptor.For<CourierAllocated>();

        descriptor.ShouldSatisfyAllConditions(
            () => descriptor.Context.ShouldBe("fixture"),
            () => descriptor.MessageTypeName.ShouldBe("carebridge.fixture.unchanged.v1"),
            () => descriptor.SchemaFileName.ShouldBe("carebridge.fixture.unchanged.v1.schema.json"));
    }

    [Theory]
    [InlineData("carebridge.care-management.case-opened", true)]
    [InlineData("carebridge.monitoring.alert-raised", true)]
    [InlineData("carebridge.care-management", false)]
    [InlineData("carebridge.Care-Management.case-opened", false)]
    [InlineData("carebridge.care_management.case-opened", false)]
    [InlineData("carebridge.care-management.case-opened.v1", false)]
    [InlineData("acme.care-management.case-opened", false)]
    public void IsValidTypeName_FollowsNamingConvention(string type, bool expected)
    {
        var valid = IntegrationEventDescriptor.IsValidTypeName(type);

        valid.ShouldBe(expected);
    }
}
