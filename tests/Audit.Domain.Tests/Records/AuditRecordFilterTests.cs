using Audit.Domain.Records;
using Audit.Domain.Tests.Support;

namespace Audit.Domain.Tests.Records;

/// <summary>The auditor's filter: validation, and which records it matches.</summary>
public sealed class AuditRecordFilterTests
{
    [Theory]
    [InlineData("00000000-0000-0000-0000-000000000000", null, null, "caseId")]
    [InlineData(null, "00000000-0000-0000-0000-000000000000", null, "actorId")]
    [InlineData(null, null, "AlertRaised", "eventType")]
    public void Create_InvalidCriterion_FailsOnIt(string? caseId, string? actorId, string? eventType, string field) =>
        AuditRecordFilter.Create(Parse(caseId), Parse(actorId), eventType, null, null).ShouldFailOn(field);

    [Theory]
    [InlineData("Alert")]
    [InlineData("care_plan")]
    [InlineData("-alert")]
    [InlineData("")]
    public void Create_InvalidSubjectType_FailsOnIt(string subjectType) =>
        AuditRecordFilter.Create(null, null, null, null, null, subjectType).ShouldFailOn("subjectType");

    [Fact]
    public void Create_TooLongSubjectType_FailsOnIt() =>
        AuditRecordFilter.Create(null, null, null, null, null, new string('a', AuditEntry.MaxSubjectTypeLength + 1)).ShouldFailOn("subjectType");

    [Fact]
    public void Create_EmptySubjectId_FailsOnIt() =>
        AuditRecordFilter.Create(null, null, null, null, null, "alert", Guid.Empty).ShouldFailOn("subjectId");

    [Fact]
    public void Create_FromAfterTo_FailsOnFrom() =>
        AuditRecordFilter.Create(null, null, null, Synthetic.Now, Synthetic.Now.AddTicks(-10)).ShouldFailOn("from");

    [Fact]
    public void Create_NormalizesTheRangeToUtcMicroseconds()
    {
        var filter = AuditRecordFilter.Create(null, null, null, Synthetic.Now.AddTicks(7).ToOffset(TimeSpan.FromHours(2)), null).ShouldSucceed();

        filter.From.ShouldBe(Synthetic.Now);
        filter.From!.Value.Offset.ShouldBe(TimeSpan.Zero);
    }

    [Fact]
    public void Matches_CombinesEveryCriterionWithAnd_BothEndsIncluded()
    {
        var actor = Guid.CreateVersion7();
        var record = Synthetic.Chain([Synthetic.TaskCompleted(actor)])[0];

        AuditRecordFilter.All.Matches(record).ShouldBeTrue();
        Filter(record.CaseId, actor, record.EventType, record.OccurredAt, record.OccurredAt).Matches(record).ShouldBeTrue();
        Filter(Guid.CreateVersion7(), null, null, null, null).Matches(record).ShouldBeFalse();
        Filter(null, Guid.CreateVersion7(), null, null, null).Matches(record).ShouldBeFalse();
        Filter(null, null, "carebridge.coordination.task-created", null, null).Matches(record).ShouldBeFalse();
        Filter(null, null, null, record.OccurredAt.AddTicks(10), null).Matches(record).ShouldBeFalse();
        Filter(null, null, null, null, record.OccurredAt.AddTicks(-10)).Matches(record).ShouldBeFalse();
        AuditRecordFilter.Create(null, null, null, null, null, record.SubjectType, record.SubjectId).ShouldSucceed().Matches(record).ShouldBeTrue();
        AuditRecordFilter.Create(null, null, null, null, null, "alert").ShouldSucceed().Matches(record).ShouldBeFalse();
        AuditRecordFilter.Create(null, null, null, null, null, null, Guid.CreateVersion7()).ShouldSucceed().Matches(record).ShouldBeFalse();
    }

    private static AuditRecordFilter Filter(Guid? caseId, Guid? actorId, string? eventType, DateTimeOffset? from, DateTimeOffset? to) =>
        AuditRecordFilter.Create(caseId, actorId, eventType, from, to).ShouldSucceed();

    private static Guid? Parse(string? value) => value is null ? null : Guid.Parse(value);
}
