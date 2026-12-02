using SampleContext.Domain.ExampleItems;

namespace SampleContext.Domain.Tests.ExampleItems;

public sealed class ExampleItemTests
{
    private static readonly DateTimeOffset Now = new(2026, 1, 15, 9, 30, 0, TimeSpan.Zero);

    [Fact]
    public void Open_WithValidTitle_CreatesOpenItem()
    {
        var item = ExampleItem.Open("  Follow-up call  ", Now);

        item.Id.ShouldNotBe(Guid.Empty);
        item.Title.ShouldBe("Follow-up call");
        item.Status.ShouldBe(ExampleItemStatus.Open);
        item.OpenedAt.ShouldBe(Now);
        item.ClosedAt.ShouldBeNull();
    }

    [Theory]
    [InlineData("")]
    [InlineData("   ")]
    public void Open_WithBlankTitle_Throws(string title)
    {
        Should.Throw<ArgumentException>(() => ExampleItem.Open(title, Now));
    }

    [Fact]
    public void Open_WithTooLongTitle_Throws()
    {
        var title = new string('x', ExampleItem.MaxTitleLength + 1);

        Should.Throw<ArgumentException>(() => ExampleItem.Open(title, Now));
    }

    [Fact]
    public void Close_WhenOpen_ClosesItem()
    {
        var item = ExampleItem.Open("Follow-up call", Now);
        var closedAt = Now.AddHours(2);

        item.Close(closedAt);

        item.Status.ShouldBe(ExampleItemStatus.Closed);
        item.ClosedAt.ShouldBe(closedAt);
    }

    [Fact]
    public void Close_WhenAlreadyClosed_Throws()
    {
        var item = ExampleItem.Open("Follow-up call", Now);
        item.Close(Now.AddHours(1));

        Should.Throw<InvalidOperationException>(() => item.Close(Now.AddHours(2)));
    }
}
