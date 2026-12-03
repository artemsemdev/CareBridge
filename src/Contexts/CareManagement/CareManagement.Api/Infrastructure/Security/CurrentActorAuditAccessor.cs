using CareBridge.BuildingBlocks.Data.Auditing;
using CareBridge.BuildingBlocks.Security;

namespace CareManagement.Api.Infrastructure.Security;

/// <summary>
/// Supplies the audit columns (<c>created_by</c>, <c>updated_by</c>) with the subject of the validated token. Outside a
/// request, for example in a message handler, there is no actor and the columns stay empty.
/// </summary>
/// <param name="currentActor">The actor of the current request.</param>
internal sealed class CurrentActorAuditAccessor(ICurrentActor currentActor) : IAuditActorAccessor
{
    public string? CurrentActor => currentActor.Actor?.Subject;
}
