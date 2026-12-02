using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using SampleContext.Domain.ExampleItems;

namespace SampleContext.Api.Infrastructure.Persistence;

/// <summary>
/// Maps <see cref="ExampleItem"/> to the <c>example_items</c> table. The aggregate stays persistence-free: EF Core binds
/// its private constructor, the audit columns and the <c>xmin</c> concurrency token are shadow properties, and the
/// status is stored as its name (CareBridge conventions).
/// </summary>
internal sealed class ExampleItemConfiguration : IEntityTypeConfiguration<ExampleItem>
{
    public void Configure(EntityTypeBuilder<ExampleItem> builder)
    {
        // Get-only properties are not mapped by convention, so they are listed here.
        builder.HasKey(item => item.Id);
        builder.Property(item => item.Id).ValueGeneratedNever();
        builder.Property(item => item.Title).HasMaxLength(ExampleItem.MaxTitleLength);
        builder.Property(item => item.OpenedAt);

        builder.HasIndex(item => item.Status);
    }
}
