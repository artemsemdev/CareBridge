using CareBridge.BuildingBlocks.Data;
using CareBridge.BuildingBlocks.Data.Conventions;
using CareBridge.BuildingBlocks.Data.Design;
using Data.Sample.Persistence;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Metadata;

namespace BuildingBlocks.Data.Tests;

/// <summary>
/// Checks the conventions on the EF Core model of the sample context. No database is needed: the context is created
/// by its design-time factory, the same way <c>dotnet ef</c> creates it.
/// </summary>
public sealed class ConventionModelTests : IDisposable
{
    private readonly SampleDbContext _context = new SampleDesignTimeDbContextFactory().CreateDbContext([]);

    private IEntityType Entity => _context.Model.FindEntityType(typeof(SampleItem)).ShouldNotBeNull();

    private StoreObjectIdentifier Table => StoreObjectIdentifier.Table(Entity.GetTableName()!, Entity.GetSchema());

    [Fact]
    public void TableColumnKeyAndIndexNames_AreSnakeCase()
    {
        Entity.GetTableName().ShouldBe("sample_items");

        Entity.GetProperties()
            .Select(property => property.GetColumnName(Table))
            .ShouldBe(
                ["id", "completed_at", "created_at", "created_by", "due_at", "name", "priority", "xmin", "status", "updated_at", "updated_by"],
                ignoreOrder: true);

        Entity.FindPrimaryKey()!.GetName().ShouldBe("pk_sample_items");
        Entity.GetIndexes().Single().GetDatabaseName().ShouldBe("ix_sample_items_status");
    }

    [Theory]
    [InlineData(nameof(SampleItem.Status))]
    [InlineData(nameof(SampleItem.Priority))]
    public void EnumProperties_AreStoredAsText(string propertyName)
    {
        var property = Entity.FindProperty(propertyName).ShouldNotBeNull();

        property.GetTypeMapping().Converter.ShouldNotBeNull().ProviderClrType.ShouldBe(typeof(string));
        property.GetColumnType().ShouldBe("text");
    }

    [Theory]
    [InlineData(nameof(SampleItem.DueAt))]
    [InlineData(nameof(SampleItem.CompletedAt))]
    [InlineData(AuditColumns.CreatedAt)]
    [InlineData(AuditColumns.UpdatedAt)]
    public void DateTimeOffsetProperties_AreConvertedToUtc_AndStoredAsTimestamptz(string propertyName)
    {
        var property = Entity.FindProperty(propertyName).ShouldNotBeNull();

        property.GetValueConverter().ShouldBeOfType<UtcDateTimeOffsetConverter>();
        property.GetColumnType().ShouldBe("timestamp with time zone");
    }

    [Fact]
    public void UtcDateTimeOffsetConverter_NormalizesTheOffset_AndKeepsTheInstant()
    {
        var converter = new UtcDateTimeOffsetConverter();
        var local = new DateTimeOffset(2026, 12, 2, 10, 0, 0, TimeSpan.FromHours(2));

        var stored = (DateTimeOffset)converter.ConvertToProvider(local)!;

        stored.Offset.ShouldBe(TimeSpan.Zero);
        stored.ShouldBe(local);
        stored.UtcDateTime.ShouldBe(new DateTime(2026, 12, 2, 8, 0, 0, DateTimeKind.Utc));
    }

    [Fact]
    public void ConcurrencyToken_IsXmin()
    {
        var property = Entity.FindProperty(ConcurrencyToken.PropertyName).ShouldNotBeNull();

        property.IsShadowProperty().ShouldBeTrue();
        property.ClrType.ShouldBe(typeof(uint));
        property.IsConcurrencyToken.ShouldBeTrue();
        property.ValueGenerated.ShouldBe(ValueGenerated.OnAddOrUpdate);
        property.GetColumnName(Table).ShouldBe("xmin");
        property.GetColumnType().ShouldBe("xid");
    }

    [Fact]
    public void AuditColumns_AreShadowProperties_WithTheDocumentedShape()
    {
        AuditColumns.IsAudited(Entity).ShouldBeTrue();

        Column(AuditColumns.CreatedAt).ShouldBe(("created_at", typeof(DateTimeOffset), false, null));
        Column(AuditColumns.UpdatedAt).ShouldBe(("updated_at", typeof(DateTimeOffset), false, null));
        Column(AuditColumns.CreatedBy).ShouldBe(("created_by", typeof(string), true, AuditColumns.ActorMaxLength));
        Column(AuditColumns.UpdatedBy).ShouldBe(("updated_by", typeof(string), true, AuditColumns.ActorMaxLength));

        (string, Type, bool, int?) Column(string name)
        {
            var property = Entity.FindProperty(name).ShouldNotBeNull();
            property.IsShadowProperty().ShouldBeTrue();
            return (property.GetColumnName(Table)!, property.ClrType, property.IsNullable, property.GetMaxLength());
        }
    }

    [Fact]
    public void ExcludedEntity_GetsNoConventions()
    {
        using var context = new ProbeContext(model => model.Entity<ProbeRow>().ExcludeFromCareBridgeConventions());

        var row = context.Model.FindEntityType(typeof(ProbeRow)).ShouldNotBeNull();

        row.FindProperty(ConcurrencyToken.PropertyName).ShouldBeNull();
        row.FindProperty(AuditColumns.CreatedAt).ShouldBeNull();
        // EF Core's default for enums: stored as numbers.
        row.FindProperty(nameof(ProbeRow.Kind))!.GetTypeMapping().Converter.ShouldNotBeNull().ProviderClrType.ShouldBe(typeof(int));
    }

    [Fact]
    public void AuditPropertyOfTheWrongType_IsRejected()
    {
        using var context = new ProbeContext(model => model.Entity<ProbeRow>().Property<string>(AuditColumns.CreatedAt));

        Should.Throw<InvalidOperationException>(() => context.Model)
            .Message.ShouldContain("reserved for the audit column created_at");
    }

    public void Dispose() => _context.Dispose();

    private sealed class ProbeRow
    {
        public int Id { get; set; }

        public DayOfWeek Kind { get; set; }
    }

    /// <summary>A context whose model each test configures; models are not cached across instances.</summary>
    private sealed class ProbeContext(Action<ModelBuilder> configure) : DbContext
    {
        protected override void OnConfiguring(DbContextOptionsBuilder optionsBuilder) =>
            optionsBuilder
                .UseCareBridgeNpgsql(CareBridgeDesignTimeDbContextFactory<SampleDbContext>.DesignTimeConnectionString)
                .ReplaceService<IModelCacheKeyFactory, PerInstanceModelCacheKeyFactory>();

        protected override void OnModelCreating(ModelBuilder modelBuilder)
        {
            modelBuilder.Entity<ProbeRow>();
            configure(modelBuilder);
            modelBuilder.ApplyCareBridgeConventions();
        }
    }

    private sealed class PerInstanceModelCacheKeyFactory : IModelCacheKeyFactory
    {
        public object Create(DbContext context, bool designTime) => (context, designTime);
    }
}
