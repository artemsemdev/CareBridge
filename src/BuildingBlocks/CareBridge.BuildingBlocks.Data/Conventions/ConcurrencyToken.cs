namespace CareBridge.BuildingBlocks.Data.Conventions;

/// <summary>
/// The optimistic concurrency token that <see cref="CareBridgeModelBuilderExtensions.ApplyCareBridgeConventions"/> adds
/// to every table-mapped entity: a <see cref="uint"/> shadow property mapped to PostgreSQL's <c>xmin</c> system
/// column, which PostgreSQL changes on every update. EF Core adds <c>WHERE xmin = @original</c> to updates and
/// deletes and throws <c>DbUpdateConcurrencyException</c> when no row matches.
/// </summary>
public static class ConcurrencyToken
{
    /// <summary>The property name. Read it with <c>context.Entry(entity).Property&lt;uint&gt;(ConcurrencyToken.PropertyName)</c>.</summary>
    public const string PropertyName = "RowVersion";

    /// <summary>The PostgreSQL system column.</summary>
    public const string ColumnName = "xmin";

    /// <summary>The PostgreSQL type of <c>xmin</c>.</summary>
    public const string ColumnType = "xid";
}
