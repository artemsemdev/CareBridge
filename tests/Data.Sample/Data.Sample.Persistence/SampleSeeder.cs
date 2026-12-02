using CareBridge.BuildingBlocks.Data.Seeding;
using Microsoft.EntityFrameworkCore;

namespace Data.Sample.Persistence;

/// <summary>
/// Seeds three synthetic items once (ADR-010). Idempotent: it does nothing when the table already has rows, so the
/// migrator can run on every start.
/// </summary>
public sealed class SampleSeeder : ISeeder<SampleDbContext>
{
    /// <summary>The seeded items. Due dates use non-UTC offsets on purpose: they are stored in UTC.</summary>
    public static IReadOnlyList<SampleItem> Items { get; } =
    [
        new() { Id = new Guid("0b0f6c1e-38a1-4f39-9d55-3b8a8f2a0001"), Name = "Book follow-up visit", Status = SampleItemStatus.Open, Priority = SampleItemPriority.High, DueAt = new DateTimeOffset(2026, 12, 7, 9, 0, 0, TimeSpan.FromHours(-5)) },
        new() { Id = new Guid("0b0f6c1e-38a1-4f39-9d55-3b8a8f2a0002"), Name = "Review medication list", Status = SampleItemStatus.InProgress, DueAt = new DateTimeOffset(2026, 12, 8, 14, 30, 0, TimeSpan.FromHours(1)) },
        new() { Id = new Guid("0b0f6c1e-38a1-4f39-9d55-3b8a8f2a0003"), Name = "Send discharge summary", Status = SampleItemStatus.Completed, Priority = SampleItemPriority.Low, DueAt = new DateTimeOffset(2026, 12, 1, 12, 0, 0, TimeSpan.Zero), CompletedAt = new DateTimeOffset(2026, 12, 1, 11, 15, 0, TimeSpan.Zero) },
    ];

    /// <inheritdoc />
    public async Task SeedAsync(SampleDbContext context, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(context);

        if (await context.SampleItems.AnyAsync(cancellationToken))
        {
            return;
        }

        context.SampleItems.AddRange(Items.Select(item => new SampleItem
        {
            Id = item.Id,
            Name = item.Name,
            Status = item.Status,
            Priority = item.Priority,
            DueAt = item.DueAt,
            CompletedAt = item.CompletedAt,
        }));

        await context.SaveChangesAsync(cancellationToken);
    }
}
