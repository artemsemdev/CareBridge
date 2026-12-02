using CareBridge.BuildingBlocks.Data.Conventions;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace CareBridge.BuildingBlocks.Data;

/// <summary>
/// The CareBridge model conventions, exposed as a <see cref="ModelBuilder"/> extension rather than a base
/// <see cref="DbContext"/> so that a context keeps its own base class (Wolverine's EF Core integration in #39, for
/// example) and opts in with one line at the end of <c>OnModelCreating</c>:
/// <code>
/// protected override void OnModelCreating(ModelBuilder modelBuilder)
/// {
///     modelBuilder.ApplyConfigurationsFromAssembly(typeof(MyDbContext).Assembly);
///     modelBuilder.ApplyCareBridgeConventions();
/// }
/// </code>
/// </summary>
/// <remarks>
/// snake_case naming is not part of the model: it is an options-level convention applied by
/// <see cref="CareBridgeNpgsqlOptionsExtensions.UseCareBridgeNpgsql"/>.
/// </remarks>
public static class CareBridgeModelBuilderExtensions
{
    private const string ExcludedAnnotation = "CareBridge:ExcludedFromConventions";

    private static readonly UtcDateTimeOffsetConverter UtcConverter = new();

    /// <summary>
    /// Applies the conventions to every entity type configured so far, so call it last in <c>OnModelCreating</c>:
    /// <list type="bullet">
    /// <item><description>Enum properties are stored as their names (<c>text</c>), not as numbers.</description></item>
    /// <item><description><see cref="DateTimeOffset"/> properties are converted to UTC (<see cref="UtcDateTimeOffsetConverter"/>).</description></item>
    /// <item><description>
    /// Every table-mapped root entity gets the <c>xmin</c> optimistic concurrency token (<see cref="ConcurrencyToken"/>),
    /// unless it already has a concurrency token, and the audit columns <c>created_at</c>, <c>updated_at</c>,
    /// <c>created_by</c> and <c>updated_by</c> (<see cref="AuditColumns"/>), which
    /// <see cref="Auditing.AuditingSaveChangesInterceptor"/> fills in.
    /// </description></item>
    /// </list>
    /// Properties that already have a value converter are left alone. Entity types marked with
    /// <see cref="ExcludeFromCareBridgeConventions"/> are skipped entirely.
    /// </summary>
    /// <param name="modelBuilder">The model builder passed to <c>OnModelCreating</c>.</param>
    /// <returns>The same model builder, for chaining.</returns>
    public static ModelBuilder ApplyCareBridgeConventions(this ModelBuilder modelBuilder)
    {
        ArgumentNullException.ThrowIfNull(modelBuilder);

        foreach (var entityType in modelBuilder.Model.GetEntityTypes().Where(type => !IsExcluded(type)).ToList())
        {
            if (IsTableMappedRoot(entityType))
            {
                AddConcurrencyToken(entityType);
                AddAuditColumns(entityType);
            }

            ApplyValueConventions(entityType);
        }

        return modelBuilder;
    }

    /// <summary>
    /// Excludes an entity type, and the types derived from it, from <see cref="ApplyCareBridgeConventions"/>. Use it
    /// for tables whose schema another library owns, such as Wolverine's envelope tables (#39).
    /// </summary>
    /// <param name="builder">The entity type builder.</param>
    /// <returns>The same builder, for chaining.</returns>
    public static EntityTypeBuilder ExcludeFromCareBridgeConventions(this EntityTypeBuilder builder)
    {
        ArgumentNullException.ThrowIfNull(builder);

        return builder.HasAnnotation(ExcludedAnnotation, true);
    }

    private static bool IsExcluded(IMutableEntityType entityType) =>
        entityType.GetRootType().FindAnnotation(ExcludedAnnotation)?.Value is true
        || (entityType.FindOwnership()?.PrincipalEntityType is { } owner && IsExcluded(owner));

    private static bool IsTableMappedRoot(IMutableEntityType entityType) =>
        entityType.BaseType is null
        && !entityType.IsOwned()
        && !entityType.IsPropertyBag
        && entityType.FindPrimaryKey() is not null
        && entityType.GetTableName() is not null;

    private static void AddConcurrencyToken(IMutableEntityType entityType)
    {
        if (entityType.GetProperties().Any(property => property.IsConcurrencyToken))
        {
            return;
        }

        var property = entityType.AddProperty(ConcurrencyToken.PropertyName, typeof(uint));
        property.IsConcurrencyToken = true;
        property.ValueGenerated = ValueGenerated.OnAddOrUpdate;
        property.SetColumnName(ConcurrencyToken.ColumnName);
        property.SetColumnType(ConcurrencyToken.ColumnType);
    }

    private static void AddAuditColumns(IMutableEntityType entityType)
    {
        AddAuditProperty(entityType, AuditColumns.CreatedAt, typeof(DateTimeOffset), "created_at");
        AddAuditProperty(entityType, AuditColumns.UpdatedAt, typeof(DateTimeOffset), "updated_at");
        AddAuditProperty(entityType, AuditColumns.CreatedBy, typeof(string), "created_by").SetMaxLength(AuditColumns.ActorMaxLength);
        AddAuditProperty(entityType, AuditColumns.UpdatedBy, typeof(string), "updated_by").SetMaxLength(AuditColumns.ActorMaxLength);

        entityType.SetAnnotation(AuditColumns.AuditedAnnotation, true);
    }

    private static IMutableProperty AddAuditProperty(IMutableEntityType entityType, string name, Type type, string columnName)
    {
        var property = entityType.FindProperty(name) ?? entityType.AddProperty(name, type);
        var actualType = Nullable.GetUnderlyingType(property.ClrType) ?? property.ClrType;
        if (actualType != type)
        {
            throw new InvalidOperationException(
                $"{entityType.DisplayName()}.{name} is reserved for the audit column {columnName} and must be of type {type.Name}.");
        }

        property.IsNullable = type == typeof(string);
        property.SetColumnName(columnName);
        return property;
    }

    private static void ApplyValueConventions(IMutableTypeBase type)
    {
        foreach (var property in type.GetDeclaredProperties())
        {
            if (property.GetValueConverter() is not null || property.GetProviderClrType() is not null)
            {
                continue;
            }

            var clrType = Nullable.GetUnderlyingType(property.ClrType) ?? property.ClrType;
            if (clrType.IsEnum)
            {
                property.SetProviderClrType(typeof(string));
            }
            else if (clrType == typeof(DateTimeOffset))
            {
                property.SetValueConverter(UtcConverter);
            }
        }

        foreach (var complexProperty in type.GetDeclaredComplexProperties())
        {
            ApplyValueConventions(complexProperty.ComplexType);
        }
    }
}
