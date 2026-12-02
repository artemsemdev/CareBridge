using Microsoft.EntityFrameworkCore.Metadata;

namespace CareBridge.BuildingBlocks.Data.Conventions;

/// <summary>
/// Names of the audit properties and columns that <see cref="CareBridgeModelBuilderExtensions.ApplyCareBridgeConventions"/>
/// adds to every table-mapped entity. They are shadow properties unless the entity declares a property with the
/// same name, so Domain classes do not need to know about them. Read them with
/// <c>context.Entry(entity).Property&lt;DateTimeOffset&gt;(AuditColumns.CreatedAt)</c> or
/// <c>EF.Property&lt;DateTimeOffset&gt;(entity, AuditColumns.CreatedAt)</c> in queries.
/// </summary>
public static class AuditColumns
{
    /// <summary>When the row was inserted (UTC). Column <c>created_at</c>, <c>timestamptz</c>, required.</summary>
    public const string CreatedAt = nameof(CreatedAt);

    /// <summary>When the row was last inserted or updated (UTC). Column <c>updated_at</c>, <c>timestamptz</c>, required.</summary>
    public const string UpdatedAt = nameof(UpdatedAt);

    /// <summary>Who inserted the row, from <see cref="Auditing.IAuditActorAccessor"/>. Column <c>created_by</c>, optional.</summary>
    public const string CreatedBy = nameof(CreatedBy);

    /// <summary>Who last inserted or updated the row. Column <c>updated_by</c>, optional.</summary>
    public const string UpdatedBy = nameof(UpdatedBy);

    /// <summary>Maximum length of <c>created_by</c> and <c>updated_by</c>.</summary>
    public const int ActorMaxLength = 256;

    /// <summary>Annotation that marks an entity type hierarchy as audited.</summary>
    internal const string AuditedAnnotation = "CareBridge:Audited";

    /// <summary>Returns whether rows of <paramref name="entityType"/> carry the audit columns.</summary>
    public static bool IsAudited(IReadOnlyEntityType entityType)
    {
        ArgumentNullException.ThrowIfNull(entityType);

        return entityType.GetRootType().FindAnnotation(AuditedAnnotation)?.Value is true;
    }
}
