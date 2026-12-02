using CareBridge.BuildingBlocks.Data.Seeding;
using Microsoft.EntityFrameworkCore;
using SampleContext.Api.Infrastructure.Persistence;
using SampleContext.Domain.ExampleItems;

namespace SampleContext.Migrator;

/// <summary>
/// Seeds one synthetic example item (ADR-010: synthetic data only). Idempotent: it does nothing when the table already
/// has rows, because the migrator runs on every start. Seeders run in the migrator only, after the migrations, and
/// publish no integration events: seed data is not a business fact.
/// </summary>
public sealed class ExampleItemSeeder : ISeeder<SampleContextDbContext>
{
    /// <summary>The title of the seeded item.</summary>
    public const string Title = "Synthetic follow-up call";

    /// <summary>Gets when the seeded item was opened.</summary>
    public static DateTimeOffset OpenedAt { get; } = new(2026, 12, 1, 9, 0, 0, TimeSpan.Zero);

    /// <inheritdoc />
    public async Task SeedAsync(SampleContextDbContext context, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(context);

        if (await context.ExampleItems.AnyAsync(cancellationToken))
        {
            return;
        }

        context.ExampleItems.Add(ExampleItem.Open(Title, OpenedAt));
        await context.SaveChangesAsync(cancellationToken);
    }
}
