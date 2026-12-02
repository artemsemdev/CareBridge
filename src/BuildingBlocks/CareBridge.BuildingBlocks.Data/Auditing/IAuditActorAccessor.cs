namespace CareBridge.BuildingBlocks.Data.Auditing;

/// <summary>
/// Supplies the identifier written to the <c>created_by</c> and <c>updated_by</c> audit columns, for example the
/// signed-in user's subject claim. Optional: when no implementation is registered, both columns stay
/// <see langword="null"/>. Register it as a scoped service.
/// </summary>
public interface IAuditActorAccessor
{
    /// <summary>Gets the identifier of the user or system acting in the current scope, if any.</summary>
    string? CurrentActor { get; }
}
