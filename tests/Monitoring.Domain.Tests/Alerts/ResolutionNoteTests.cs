using Monitoring.Domain.Alerts;
using Monitoring.Domain.Tests.Support;

namespace Monitoring.Domain.Tests.Alerts;

/// <summary>The resolution note: trimmed, 1 to 1000 characters.</summary>
public sealed class ResolutionNoteTests
{
    [Theory]
    [InlineData("x")]
    [InlineData("  Called the patient.  ")]
    public void Create_Valid_IsTrimmed(string value) =>
        ResolutionNote.Create(value).ShouldSucceed().Value.ShouldBe(value.Trim());

    [Fact]
    public void Create_AtTheLimit_Succeeds() =>
        ResolutionNote.Create(new string('n', ResolutionNote.MaxLength)).ShouldSucceed().ToString().Length.ShouldBe(ResolutionNote.MaxLength);

    [Fact]
    public void Create_SurroundingWhiteSpace_DoesNotCountTowardTheLimit() =>
        ResolutionNote.Create("  " + new string('n', ResolutionNote.MaxLength) + "\n").ShouldSucceed();

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData(" \t\n ")]
    public void Create_Blank_FailsOnTheNote(string? value) =>
        ResolutionNote.Create(value).ShouldFailOn("note").Problem.ShouldBe("A resolution note is required.");

    [Fact]
    public void Create_TooLong_FailsOnTheNote() =>
        ResolutionNote.Create(new string('n', ResolutionNote.MaxLength + 1)).ShouldFailOn("note");
}
