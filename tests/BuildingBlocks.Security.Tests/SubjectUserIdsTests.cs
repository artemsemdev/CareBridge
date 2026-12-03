using CareBridge.BuildingBlocks.Security;

namespace BuildingBlocks.Security.Tests;

/// <summary>
/// A subject maps to the same user id in every context and every release: a GUID subject as it is, any other subject as
/// an RFC 9562 version 8 name-based UUID. The expected values were computed independently of this code (Python's
/// <c>hashlib</c> and <c>uuid</c>), so a change of the algorithm or the namespace fails here.
/// </summary>
public sealed class SubjectUserIdsTests
{
    [Theory]
    [InlineData("synthetic-persona-cora", "2a0b08b6-19ae-882c-a8b2-dbb0b431f3e2")]
    [InlineData("synthetic-persona-omar", "169d2fd8-f762-86c5-b57a-59187e7e58df")]
    public void FromSubject_IsTheNameBasedUuidOfANonGuidSubject(string subject, string expected)
    {
        SubjectUserIds.FromSubject(subject).ShouldBe(Guid.Parse(expected));
    }

    [Fact]
    public void FromSubject_KeepsAGuidSubject()
    {
        var subject = Guid.Parse("0f8fad5b-d9cb-469f-a165-70867728950e");

        SubjectUserIds.FromSubject(subject.ToString()).ShouldBe(subject);
    }

    [Fact]
    public void FromSubject_SetsTheVersionAndVariantOfRfc9562()
    {
        var text = SubjectUserIds.FromSubject("synthetic-persona-dr-lee").ToString();

        text[14].ShouldBe('8', "the version nibble");
        text[19].ShouldBeOneOf('8', '9', 'a', 'b');
    }

    [Fact]
    public void FromSubject_GivesDifferentSubjectsDifferentIds()
    {
        SubjectUserIds.FromSubject("synthetic-persona-cora").ShouldNotBe(SubjectUserIds.FromSubject("synthetic-persona-cora2"));
    }

    [Fact]
    public void FromSubject_RefusesAnEmptySubject()
    {
        Should.Throw<ArgumentException>(() => SubjectUserIds.FromSubject(string.Empty));
    }
}
